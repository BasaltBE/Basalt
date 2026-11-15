using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Channels;
using BasaltBE.Network.Connections;
using BasaltBE.Network.Discovery;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Signaling;
using BasaltBE.Network.Types;
using BasaltBE.Logging;

namespace BasaltBE.Network;

public sealed class NetworkServer : IDisposable {
    private static readonly ScopedLogger Log = Logger.Scoped("NetherNet");

    private const int MaximumOutgoingMessages = 8192;
    private const long MaximumTotalQueuedSendBytes = 64L * 1024 * 1024;

    private readonly NetworkServerOptions options;
    private readonly IServerIdentity identity;
    private readonly bool ownsIdentity;
    private readonly Channel<NetworkEvent> incoming;
    private readonly Queue<OutgoingMessage> outgoing = new();
    private readonly object outgoingSync = new();
    private bool outgoingCompleted;
    private readonly ConcurrentDictionary<TransportPeer, NethernetConnection> connections = new();
    private readonly ConcurrentDictionary<TransportPeer, Task> monitors = new();
    private readonly ConcurrentDictionary<NetworkPeer, TransportPeer> peers = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly SemaphoreSlim peerCapacity;
    private readonly Lock disposeSync = new();
    private CancellationTokenRegistration startupCancellation;
    private Task? disposeTask;
    private Task? messageTask;
    private Thread? sendThread;
    private LanDiscovery? discovery;
    private HttpSignalingListener? http;
    private int started;
    private int disposed;
    private long nextPeer;
    private long queuedSendBytes;

    private readonly record struct OutgoingMessage(
        NethernetConnection Connection,
        byte[] Buffer,
        int Length,
        DeliveryMode Reliability
    );

    public NetworkServer(NetworkServerOptions options, IServerIdentity? identity = null) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Advertisement);
        if (options.MaximumPeers < 1 || options.MaximumQueuedMessages < 1 || options.MaximumQueuedSendBytes < 1 || options.MaximumSdpLength < 1 ||
            options.MaximumPacketLength < 1 || options.ReliableFragmentLength is < 1 or > 262_143 ||
            options.UnreliableFragmentLength is < 1 or > 262_143 || options.NegotiationTimeout <= TimeSpan.Zero ||
            options.RequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
        this.options = options;
        this.identity = identity ?? new ServerIdentity(options.IdentityKeyPath);
        ownsIdentity = identity is null;
        peerCapacity = new SemaphoreSlim(options.MaximumPeers, options.MaximumPeers);
        incoming = Channel.CreateBounded<NetworkEvent>(new BoundedChannelOptions(options.MaximumQueuedMessages) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    internal ulong NetworkId { get; private set; }

    private async ValueTask StartTransportAsync(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("NetherNet server has already started.");
        try {
            NetworkId = options.NetworkId == 0 ? RandomNetworkId() : options.NetworkId;
            sendThread = new Thread(SendLoop) { IsBackground = true, Name = "NetherNet Send" };
            sendThread.Start();
            discovery = new LanDiscovery(options, identity, NetworkId, AcceptAsync);
            http = new HttpSignalingListener(options, identity, AcceptAsync);
            startupCancellation = cancellationToken.Register(static state => ((NetworkServer)state!).StopOnCancellation(), this);
            if (cancellationToken.IsCancellationRequested) {
                startupCancellation.Dispose();
                await DisposeCoreAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
        } catch {
            await DisposeCoreAsync().ConfigureAwait(false);
            throw;
        }
    }

    public void Start(Action<NetworkEvent> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        StartTransportAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
        messageTask = DispatchMessagesAsync(handler);
    }

    public ulong GetQueuedSendBytes(NetworkPeer peer) =>
        peers.TryGetValue(peer, out TransportPeer transportPeer) &&
        connections.TryGetValue(transportPeer, out NethernetConnection? connection)
            ? connection.QueuedSendBytes
            : 0;

    public void Send(NetworkPeer peer, ReadOnlyMemory<byte> payload, DeliveryMode reliability = DeliveryMode.Reliable) {
        if (!peers.TryGetValue(peer, out TransportPeer transportPeer) ||
            !connections.TryGetValue(transportPeer, out NethernetConnection? connection))
            throw new PeerDisconnectedException(peer);

        int fragmentLength = reliability == DeliveryMode.Reliable
            ? options.ReliableFragmentLength
            : options.UnreliableFragmentLength;
        int fragmentCount = Math.Max(1, 1 + (payload.Length - 1) / fragmentLength);
        if (payload.Length > options.MaximumPacketLength || fragmentCount > 256 ||
            (reliability == DeliveryMode.Unreliable && fragmentCount != 1))
            throw new ArgumentOutOfRangeException(nameof(payload), "The message exceeds the NetherNet framing limit.");
        if (!connection.ReserveQueuedSendBytes(payload.Length)) {
            Log.Warn($"Closing peer {peer.Value}: outgoing queue limit reached.");
            connection.Close(new IOException("NetherNet outgoing queue is full."));
            return;
        }
        if (!ReserveQueuedSendBytes(payload.Length)) {
            connection.ReleaseQueuedSendBytes(payload.Length);
            Log.Warn($"Closing peer {peer.Value}: server outgoing queue limit reached.");
            connection.Close(new IOException("NetherNet server outgoing queue is full."));
            return;
        }

        byte[]? buffer = null;
        try {
            buffer = ArrayPool<byte>.Shared.Rent(Math.Max(payload.Length, 1));
            payload.Span.CopyTo(buffer);
            lock (outgoingSync) {
                if (!outgoingCompleted && outgoing.Count < MaximumOutgoingMessages) {
                    outgoing.Enqueue(new OutgoingMessage(connection, buffer, payload.Length, reliability));
                    if (outgoing.Count == 1) Monitor.Pulse(outgoingSync);
                    return;
                }
            }
        } catch {
            connection.ReleaseQueuedSendBytes(payload.Length);
            Interlocked.Add(ref queuedSendBytes, -payload.Length);
            if (buffer is not null) {
                CryptographicOperations.ZeroMemory(buffer.AsSpan(0, payload.Length));
                ArrayPool<byte>.Shared.Return(buffer);
            }
            throw;
        }

        connection.ReleaseQueuedSendBytes(payload.Length);
        Interlocked.Add(ref queuedSendBytes, -payload.Length);
        CryptographicOperations.ZeroMemory(buffer!.AsSpan(0, payload.Length));
        ArrayPool<byte>.Shared.Return(buffer);
        Log.Warn($"Closing peer {peer.Value}: outgoing queue is full.");
        connection.Close(new IOException("NetherNet outgoing queue is full."));
    }

    public void Disconnect(NetworkPeer peer) {
        if (peers.TryGetValue(peer, out TransportPeer transportPeer) &&
            connections.TryGetValue(transportPeer, out NethernetConnection? connection))
            connection.Close(new IOException("The server closed the connection."));
    }

    private ValueTask DisposeCoreAsync() {
        lock (disposeSync)
            return new ValueTask(disposeTask ??= DisposeTransportAsync());
    }

    public void Dispose() => DisposeCoreAsync().AsTask().GetAwaiter().GetResult();

    private async Task DisposeTransportAsync() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        cancellation.Cancel();
        startupCancellation.Dispose();
        incoming.Writer.TryComplete();
        lock (outgoingSync) {
            outgoingCompleted = true;
            Monitor.PulseAll(outgoingSync);
        }
        if (sendThread is not null && sendThread != Thread.CurrentThread)
            sendThread.Join();
        if (messageTask is not null) await messageTask.ConfigureAwait(false);
        if (http is not null) await http.DisposeAsync().ConfigureAwait(false);
        if (discovery is not null) await discovery.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(connections.Values.Select(connection => connection.DisposeAsync().AsTask())).ConfigureAwait(false);
        await Task.WhenAll(monitors.Values).ConfigureAwait(false);
        if (ownsIdentity) identity.Dispose();
        peerCapacity.Dispose();
        cancellation.Dispose();
    }

    private void SendLoop() {
        while (true) {
            OutgoingMessage message;
            lock (outgoingSync) {
                while (outgoing.Count == 0 && !outgoingCompleted) Monitor.Wait(outgoingSync);
                if (outgoing.Count == 0) return;
                message = outgoing.Dequeue();
            }

            try {
                if (!message.Connection.Completion.IsCompleted)
                    message.Connection.SendAsync(message.Buffer.AsMemory(0, message.Length), message.Reliability)
                        .AsTask().GetAwaiter().GetResult();
            } catch (Exception error) {
                Log.Warn($"Send to peer {message.Connection.Peer.ConnectionId} failed: {error.Message}");
                message.Connection.Close(error);
            } finally {
                message.Connection.ReleaseQueuedSendBytes(message.Length);
                Interlocked.Add(ref queuedSendBytes, -message.Length);
                CryptographicOperations.ZeroMemory(message.Buffer.AsSpan(0, message.Length));
                ArrayPool<byte>.Shared.Return(message.Buffer);
            }
        }
    }

    private bool ReserveQueuedSendBytes(int length) {
        long current = Volatile.Read(ref queuedSendBytes);
        while (current + length <= MaximumTotalQueuedSendBytes) {
            long reserved = Interlocked.CompareExchange(ref queuedSendBytes, current + length, current);
            if (reserved == current) return true;
            current = reserved;
        }

        return false;
    }

    private async Task DispatchMessagesAsync(Action<NetworkEvent> handler) {
        try {
            await foreach (NetworkEvent message in incoming.Reader.ReadAllAsync(cancellation.Token).ConfigureAwait(false)) {
                try {
                    handler(message);
                } catch (Exception error) {
                    Log.Error($"NetherNet message handler failed: {error.Message}");
                }
            }
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private void StopOnCancellation() {
        _ = DisposeCoreAsync().AsTask().ContinueWith(task =>
            Log.Error($"NetherNet shutdown failed: {task.Exception?.GetBaseException().Message}"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private ValueTask AcceptAsync(TransportPeer transportPeer, NethernetConnection connection) {
        if (!peerCapacity.Wait(0)) throw new InvalidOperationException("NetherNet server is at capacity.");
        if (!connections.TryAdd(transportPeer, connection)) {
            peerCapacity.Release();
            throw new InvalidOperationException("Duplicate NetherNet peer.");
        }
        NetworkPeer peer = new(checked((ulong)Interlocked.Increment(ref nextPeer)));
        if (!peers.TryAdd(peer, transportPeer)) {
            connections.TryRemove(transportPeer, out _);
            peerCapacity.Release();
            throw new InvalidOperationException("Duplicate network peer handle.");
        }
        Lock eventSync = new();
        int connectionState = 0;
        bool PublishConnected() {
            lock (eventSync) {
                if (connectionState == 1) return true;
                if (connectionState == -1) return false;
                if (!incoming.Writer.TryWrite(new NetworkEvent(NetworkEventType.Connected, peer,
                    DeliveryMode.Reliable, ReadOnlyMemory<byte>.Empty))) {
                    connectionState = -1;
                    return false;
                }
                connectionState = 1;
                return true;
            }
        }

        connection.MessageHandler = message => {
            lock (eventSync) {
                NetworkEvent networkEvent = new(NetworkEventType.Payload, peer, message.Delivery, message.Payload);
                if (!PublishConnected() || !incoming.Writer.TryWrite(networkEvent))
                    connection.Close(new IOException("NetherNet receive queue is full."));
            }
        };
        Task monitor = ObserveConnectionAsync(transportPeer, peer, connection, PublishConnected, eventSync, () => connectionState == 1);
        monitors[transportPeer] = monitor;
        _ = monitor.ContinueWith(completed => {
            if (monitors.TryGetValue(transportPeer, out Task? current) && ReferenceEquals(current, completed))
                monitors.TryRemove(transportPeer, out _);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return ValueTask.CompletedTask;
    }

    private async Task ObserveConnectionAsync(
        TransportPeer transportPeer,
        NetworkPeer peer,
        NethernetConnection connection,
        Func<bool> publishConnected,
        Lock eventSync,
        Func<bool> wasConnected
    ) {
        try {
            await connection.ChannelsReady.WaitAsync(options.NegotiationTimeout, cancellation.Token).ConfigureAwait(false);
            if (!publishConnected()) throw new IOException("NetherNet event queue is full.");
            Exception? failure = await connection.Completion.ConfigureAwait(false);
            if (failure is not null and not ObjectDisposedException)
                Log.Warn($"Peer {transportPeer.NetworkId}/{transportPeer.ConnectionId} closed: {failure.Message}");
        } catch (Exception error) when (error is OperationCanceledException or TimeoutException or ChannelClosedException or IOException) {
            if (error is not OperationCanceledException || !cancellation.IsCancellationRequested)
                Log.Error($"Peer {transportPeer.NetworkId}/{transportPeer.ConnectionId} failed: {error.Message}");
        } finally {
            connections.TryRemove(transportPeer, out _);
            peers.TryRemove(peer, out _);
            bool connected;
            lock (eventSync) connected = wasConnected();
            try {
                if (connected)
                    await incoming.Writer.WriteAsync(new NetworkEvent(NetworkEventType.Disconnected, peer,
                        DeliveryMode.Unreliable, ReadOnlyMemory<byte>.Empty), cancellation.Token).ConfigureAwait(false);
            } catch (Exception error) when (error is ChannelClosedException or OperationCanceledException) {
            } finally {
                peerCapacity.Release();
            }
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ulong RandomNetworkId() {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
