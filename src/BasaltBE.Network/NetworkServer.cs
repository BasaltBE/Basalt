using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using BasaltBE.Logging;
using BasaltBE.Network.Connections;
using BasaltBE.Network.Enums;
using BasaltBE.Network.NetherNet;
using BasaltBE.Network.Types;

namespace BasaltBE.Network;

public sealed class NetworkServer : IDisposable {
    private static readonly ScopedLogger Log = Logger.Scoped("NetherNet");

    private const int MaximumOutgoingMessages = 8192;
    private const long MaximumTotalQueuedSendBytes = 64L * 1024 * 1024;
    private const int ReliableFrameBytes = 8 * 1024;
    private const int UnreliableFragmentBytes = 16 * 1024;
    private const int SctpBundledLimit = 1136;
    private const int MaxBatchFrames = 32;
    private const int FragmentBatchFrames = 16;
    private const int FramesPerPeerTurn = 32;

    private static readonly long BackoffIntervalTicks = Math.Max(1, Stopwatch.Frequency / 5000); // ~200 us
    private static readonly long ActiveSpinBudgetTicks = Math.Max(1, Stopwatch.Frequency / 500); // 2 ms

    private readonly NetworkServerOptions options;
    private readonly bool ephemeralIdentity;
    private readonly Channel<NetworkEvent> incoming;
    private readonly Lock connectSync = new();
    private readonly ConcurrentDictionary<NativePeerKey, PeerSession> sessionsByTransport = new();
    private readonly ConcurrentDictionary<NetworkPeer, PeerSession> sessionsByPeer = new();
    private readonly ConcurrentDictionary<NetworkPeer, TransportPeer> peers = new();
    private readonly object schedSync = new();
    private readonly Queue<PeerSession> readyPeers = new();
    private readonly List<PeerSession> backoffPeers = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly Lock disposeSync = new();
    private NethernetServer? nativeServer;
    private Thread? sendThread;
    private Task? messageTask;
    private string? tempCertPath;
    private string? tempKeyPath;
    private long queuedSendBytes;
    private int queuedMessageCount;
    private bool stopping;
    private bool poolInboundPayloads;
    private int started;
    private int disposed;
    private long nextPeer;

    private readonly record struct NativePeerKey(ulong RemoteId, ulong ConnectionId);

    private sealed class SharedSendBuffer(byte[] buffer, int count) {
        private int remaining = count;

        internal void Release() {
            if (Interlocked.Decrement(ref remaining) == 0)
                ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private struct QueuedMessage {
        internal byte[] Buffer;
        internal SharedSendBuffer? Shared;
        internal int PayloadOffset;
        internal int PayloadLength;
        internal int FragmentLength;
        internal int FragmentCount;
        internal int FragmentIndex;
        internal NetherNet.Channel Channel;
        internal bool PreFramed;
    }

    private struct MessageRing {
        private QueuedMessage[]? items;
        private int head;
        private int count;

        internal readonly int Count => count;
        internal readonly ref QueuedMessage this[int index] => ref items![(head + index) & (items.Length - 1)];

        internal void Enqueue(in QueuedMessage item) {
            if (items is null) {
                items = new QueuedMessage[8];
            } else if (count == items.Length) {
                QueuedMessage[] next = new QueuedMessage[items.Length * 2];
                int tail = items.Length - head;
                Array.Copy(items, head, next, 0, Math.Min(count, tail));
                if (count > tail) Array.Copy(items, 0, next, tail, count - tail);
                items = next;
                head = 0;
            }
            items[(head + count) & (items.Length - 1)] = item;
            count++;
        }

        internal QueuedMessage Dequeue() {
            QueuedMessage item = items![head];
            items[head] = default;
            head = (head + 1) & (items.Length - 1);
            count--;
            return item;
        }

        internal void DrainTo(ref MessageRing target) {
            if (count == 0) return;
            if (target.count == 0) {
                (target, this) = (this, target);
                return;
            }
            while (count > 0) target.Enqueue(Dequeue());
        }
    }

    private sealed class PeerSession {
        private readonly int maximumQueuedSendBytes;
        private long queuedBytes;
        private int connectedPublished;
        private int closed;

        internal PeerSession(
            TransportPeer transportPeer,
            NetworkPeer peer,
            int maximumPacketLength,
            int reliableFragmentLength,
            int unreliableFragmentLength,
            int maximumQueuedSendBytes,
            bool poolPayloads
        ) {
            TransportPeer = transportPeer;
            Key = new NativePeerKey(transportPeer.NetworkId, transportPeer.ConnectionId);
            Peer = peer;
            this.maximumQueuedSendBytes = maximumQueuedSendBytes;
            FrameReader = new NethernetFrameReader(
                maximumPacketLength,
                reliableFragmentLength,
                unreliableFragmentLength,
                poolPayloads);
        }

        internal TransportPeer TransportPeer { get; }
        internal NativePeerKey Key { get; }
        internal NetworkPeer Peer { get; }
        internal NethernetFrameReader FrameReader { get; }
        internal Lock ReceiveSync { get; } = new();
        internal Lock SendSync { get; } = new();
        internal MessageRing Outgoing;
        internal MessageRing LocalPending;
        internal bool Scheduled;
        internal long RetryAfterTimestamp;

        internal ulong QueuedSendBytes => (ulong)Math.Max(0, Volatile.Read(ref queuedBytes));
        internal bool IsClosed => Volatile.Read(ref closed) != 0;
        internal bool WasConnected => Volatile.Read(ref connectedPublished) != 0;

        internal void MarkConnectedPublished() => Volatile.Write(ref connectedPublished, 1);
        internal bool TryMarkClosed() => Interlocked.Exchange(ref closed, 1) == 0;

        internal bool ReserveQueuedBytes(int length) {
            long current = Volatile.Read(ref queuedBytes);
            while (current + length <= maximumQueuedSendBytes) {
                long prev = Interlocked.CompareExchange(ref queuedBytes, current + length, current);
                if (prev == current) return true;
                current = prev;
            }
            return false;
        }

        internal void ReleaseQueuedBytes(int length) => Interlocked.Add(ref queuedBytes, -length);
    }

    public NetworkServer(NetworkServerOptions options, IServerIdentity? identity = null) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Advertisement);
        if (options.MaximumPeers < 1 || options.MaximumQueuedMessages < 1 || options.MaximumQueuedSendBytes < 1 ||
            options.MaximumSdpLength < 1 || options.MaximumPacketLength < 1 ||
            options.ReliableFragmentLength is < 1 or > 262_143 ||
            options.UnreliableFragmentLength is < 1 or > 262_143 ||
            options.NegotiationTimeout <= TimeSpan.Zero || options.RequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));

        this.options = options;
        ephemeralIdentity = identity is not null;
        incoming = System.Threading.Channels.Channel.CreateBounded<NetworkEvent>(new BoundedChannelOptions(options.MaximumQueuedMessages) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    internal ulong NetworkId { get; private set; }

    public void Start(Action<NetworkEvent> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        StartInternal(message => {
            handler(message);
            return false;
        }, poolInbound: false);
    }

    internal void StartPooled(Func<NetworkEvent, bool> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        StartInternal(handler, poolInbound: true);
    }

    private void StartInternal(Func<NetworkEvent, bool> handler, bool poolInbound) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.Exchange(ref started, 1) != 0)
            throw new InvalidOperationException("NetherNet server has already started.");

        poolInboundPayloads = poolInbound;
        try {
            NetworkId = options.NetworkId == 0 ? RandomNetworkId() : options.NetworkId;

            string? certPath = string.IsNullOrWhiteSpace(options.TlsCertificatePath) ? null : options.TlsCertificatePath;
            string? keyPath = string.IsNullOrWhiteSpace(options.TlsPrivateKeyPath) ? null : options.TlsPrivateKeyPath;
            if (options.TlsCertificate is not null) {
                WriteTlsFiles(options.TlsCertificate, out tempCertPath, out tempKeyPath);
                certPath = tempCertPath;
                keyPath = tempKeyPath;
            }

            bool useTls = options.Tls ?? (certPath is not null || keyPath is not null);
            Options signalingOptions = new() {
                Tls = Convert.ToByte(useTls),
                EphemeralIdentity = Convert.ToByte(ephemeralIdentity),
                TlsCertificatePath = certPath,
                TlsPrivateKeyPath = keyPath,
                LanAddress = FormatAddress(options.DiscoveryAddress),
                HttpAddress = FormatAddress(options.HttpAddress),
                RtcAddress = FormatRtcAddress(options.HttpAddress),
                AdvertisedAddress = string.IsNullOrWhiteSpace(options.AdvertisedAddress) ? null : options.AdvertisedAddress.Trim(),
                MaxPeers = (uint)options.MaximumPeers
            };

            NethernetServer server = new(NetworkId, options.Advertisement, signalingOptions, options.IdentityKeyPath);
            nativeServer = server;
            server.SetStateCallback(OnNativeState, OnCallbackError);
            server.SetDataCallback(OnNativeData, OnCallbackError);

            sendThread = new Thread(SendLoop) { IsBackground = true, Name = "NetherNet Send" };
            sendThread.Start();

            server.Start(OnCallbackError);
            messageTask = DispatchMessagesAsync(handler);
        } catch {
            Dispose();
            throw;
        }
    }

    public ulong GetQueuedSendBytes(NetworkPeer peer) =>
        sessionsByPeer.TryGetValue(peer, out PeerSession? session) ? session.QueuedSendBytes : 0;

    public void Send(NetworkPeer peer, ReadOnlyMemory<byte> payload, DeliveryMode reliability = DeliveryMode.Reliable) {
        if (!sessionsByPeer.TryGetValue(peer, out PeerSession? session) || session.IsClosed)
            throw new PeerDisconnectedException(peer);
        if (!ComputeFraming(payload.Length, reliability, out int fragmentLength, out int fragmentCount))
            throw new ArgumentOutOfRangeException(nameof(payload), "The message exceeds the NetherNet framing limit.");
        if (!TryReserveSendCapacity(session, payload.Length))
            return;

        bool preFramed = fragmentCount == 1;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(preFramed ? payload.Length + 1 : payload.Length);
        if (preFramed) {
            buffer[0] = 0;
            payload.Span.CopyTo(buffer.AsSpan(1));
        } else {
            payload.Span.CopyTo(buffer);
        }

        EnqueueReservedBuffer(session, buffer, null, 0, payload.Length, fragmentLength, fragmentCount, preFramed, reliability);
    }

    internal void SendOwned(
        NetworkPeer peer,
        byte[] buffer,
        int payloadOffset,
        int payloadLength,
        DeliveryMode reliability = DeliveryMode.Reliable
    ) {
        if (payloadOffset < 0 || payloadLength < 0 || payloadOffset + payloadLength > buffer.Length ||
            !ComputeFraming(payloadLength, reliability, out int fragmentLength, out int fragmentCount)) {
            ArrayPool<byte>.Shared.Return(buffer);
            throw new ArgumentOutOfRangeException(nameof(payloadLength), "The message exceeds the NetherNet framing limit.");
        }

        if (!sessionsByPeer.TryGetValue(peer, out PeerSession? session) || session.IsClosed) {
            ArrayPool<byte>.Shared.Return(buffer);
            throw new PeerDisconnectedException(peer);
        }

        if (!TryReserveSendCapacity(session, payloadLength)) {
            ArrayPool<byte>.Shared.Return(buffer);
            return;
        }

        bool preFramed = fragmentCount == 1 && payloadOffset == 1;
        if (preFramed) {
            buffer[0] = 0;
            payloadOffset = 0;
        }

        EnqueueReservedBuffer(session, buffer, null, payloadOffset, payloadLength, fragmentLength, fragmentCount, preFramed, reliability);
    }

    internal void SendShared(
        ReadOnlySpan<NetworkPeer> peers,
        byte[] buffer,
        int payloadOffset,
        int payloadLength,
        DeliveryMode reliability = DeliveryMode.Reliable
    ) {
        if (peers.IsEmpty) {
            ArrayPool<byte>.Shared.Return(buffer);
            return;
        }
        if (payloadOffset < 0 || payloadLength < 0 || payloadOffset + payloadLength > buffer.Length ||
            !ComputeFraming(payloadLength, reliability, out int fragmentLength, out int fragmentCount)) {
            ArrayPool<byte>.Shared.Return(buffer);
            throw new ArgumentOutOfRangeException(nameof(payloadLength), "The message exceeds the NetherNet framing limit.");
        }

        bool preFramed = fragmentCount == 1 && payloadOffset == 1;
        if (preFramed) {
            buffer[0] = 0;
            payloadOffset = 0;
        }

        SharedSendBuffer shared = new(buffer, peers.Length);
        for (int index = 0; index < peers.Length; index++) {
            if (!sessionsByPeer.TryGetValue(peers[index], out PeerSession? session) || session.IsClosed ||
                !TryReserveSendCapacity(session, payloadLength)) {
                shared.Release();
                continue;
            }

            EnqueueReservedBuffer(session, buffer, shared, payloadOffset, payloadLength, fragmentLength, fragmentCount, preFramed, reliability);
        }
    }

    private bool ComputeFraming(int payloadLength, DeliveryMode reliability, out int fragmentLength, out int fragmentCount) {
        int configuredLimit = reliability == DeliveryMode.Reliable
            ? options.ReliableFragmentLength
            : options.UnreliableFragmentLength;
        int validationFragments = Math.Max(1, 1 + (payloadLength - 1) / configuredLimit);
        if (payloadLength > options.MaximumPacketLength || validationFragments > 256 ||
            (reliability == DeliveryMode.Unreliable && validationFragments != 1)) {
            fragmentLength = 0;
            fragmentCount = 0;
            return false;
        }

        int minFragmentFor256 = payloadLength == 0 ? 1 : (payloadLength + 255) / 256;
        int target = reliability == DeliveryMode.Reliable ? ReliableFrameBytes - 1 : UnreliableFragmentBytes;
        fragmentLength = Math.Min(configuredLimit, Math.Max(target, minFragmentFor256));
        fragmentCount = Math.Max(1, 1 + (payloadLength - 1) / fragmentLength);
        return true;
    }

    private bool TryReserveSendCapacity(PeerSession session, int payloadLength) {
        if (!session.ReserveQueuedBytes(payloadLength)) {
            Log.Warn($"Closing peer {session.Peer.Value}: outgoing queue limit reached.");
            CloseSession(session, disconnectNative: true);
            return false;
        }
        if (!ReserveGlobalSendBytes(payloadLength)) {
            session.ReleaseQueuedBytes(payloadLength);
            Log.Warn($"Closing peer {session.Peer.Value}: server outgoing queue limit reached.");
            CloseSession(session, disconnectNative: true);
            return false;
        }
        if (!TryReserveMessageSlot()) {
            session.ReleaseQueuedBytes(payloadLength);
            Interlocked.Add(ref queuedSendBytes, -payloadLength);
            Log.Warn($"Closing peer {session.Peer.Value}: outgoing queue is full.");
            CloseSession(session, disconnectNative: true);
            return false;
        }
        return true;
    }

    private void EnqueueReservedBuffer(
        PeerSession session,
        byte[] buffer,
        SharedSendBuffer? shared,
        int payloadOffset,
        int payloadLength,
        int fragmentLength,
        int fragmentCount,
        bool preFramed,
        DeliveryMode reliability
    ) {
        bool queued = false;
        lock (session.SendSync) {
            if (!session.IsClosed && Volatile.Read(ref disposed) == 0) {
                session.Outgoing.Enqueue(new QueuedMessage {
                    Buffer = buffer,
                    Shared = shared,
                    PayloadOffset = payloadOffset,
                    PayloadLength = payloadLength,
                    FragmentLength = fragmentLength,
                    FragmentCount = fragmentCount,
                    FragmentIndex = 0,
                    Channel = reliability == DeliveryMode.Reliable ? NetherNet.Channel.Reliable : NetherNet.Channel.Unreliable,
                    PreFramed = preFramed
                });
                queued = true;

                if (!session.Scheduled) {
                    lock (schedSync) {
                        if (!stopping && !session.Scheduled) {
                            session.Scheduled = true;
                            readyPeers.Enqueue(session);
                            if (readyPeers.Count == 1) Monitor.Pulse(schedSync);
                        }
                    }
                }
            }
        }

        if (!queued) {
            session.ReleaseQueuedBytes(payloadLength);
            Interlocked.Add(ref queuedSendBytes, -payloadLength);
            Interlocked.Decrement(ref queuedMessageCount);
            if (shared is not null) shared.Release();
            else ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Disconnect(NetworkPeer peer) {
        if (sessionsByPeer.TryGetValue(peer, out PeerSession? session))
            CloseSession(session, disconnectNative: true);
    }

    public void Dispose() {
        lock (disposeSync) {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        }

        cancellation.Cancel();
        StopSendWorker();
        incoming.Writer.TryComplete();

        Interlocked.Exchange(ref nativeServer, null)?.Dispose();

        if (messageTask is not null)
            messageTask.GetAwaiter().GetResult();

        while (incoming.Reader.TryRead(out NetworkEvent leftover)) {
            if (leftover.PooledBuffer is { } rented)
                ArrayPool<byte>.Shared.Return(rented);
        }

        PeerSession[] remaining = [.. sessionsByTransport.Values];
        sessionsByTransport.Clear();
        sessionsByPeer.Clear();
        peers.Clear();

        foreach (PeerSession session in remaining) {
            session.TryMarkClosed();
            lock (session.SendSync) {
                ClearRing(session, ref session.LocalPending);
                ClearRing(session, ref session.Outgoing);
            }
            lock (session.ReceiveSync)
                session.FrameReader.Clear();
        }

        DeleteTempFile(tempCertPath);
        DeleteTempFile(tempKeyPath);
        tempCertPath = null;
        tempKeyPath = null;
        cancellation.Dispose();
    }

    private void OnNativeState(ulong remoteId, ulong connectionId, PeerEvent peerEvent) {
        NativePeerKey key = new(remoteId, connectionId);
        if (peerEvent == PeerEvent.Connected)
            EnsureConnectedSession(key);
        else if (sessionsByTransport.TryGetValue(key, out PeerSession? session))
            CloseSession(session, disconnectNative: false);
    }

    private void OnNativeData(ulong remoteId, ulong connectionId, NetherNet.Channel channel, ReadOnlySpan<byte> data) {
        NativePeerKey key = new(remoteId, connectionId);
        if (!sessionsByTransport.TryGetValue(key, out PeerSession? session)) {
            session = EnsureConnectedSession(key);
            if (session is null) return;
        } else if (session.IsClosed) {
            return;
        }

        string? disconnectReason = null;
        lock (session.ReceiveSync) {
            if (session.IsClosed) return;
            try {
                TransportMessage? message = session.FrameReader.Read(
                    data,
                    channel == NetherNet.Channel.Reliable,
                    session.TransportPeer);
                if (message is { } completed) {
                    NetworkEvent networkEvent = new(
                        NetworkEventType.Payload,
                        session.Peer,
                        completed.Delivery,
                        completed.Payload) {
                        PooledBuffer = completed.PooledBuffer
                    };
                    if (!incoming.Writer.TryWrite(networkEvent)) {
                        if (completed.PooledBuffer is not null)
                            ArrayPool<byte>.Shared.Return(completed.PooledBuffer);
                        disconnectReason = "NetherNet receive queue is full.";
                    }
                }
            } catch (InvalidDataException error) {
                disconnectReason = error.Message;
            }
        }

        if (disconnectReason is not null) {
            Log.Warn($"Closing peer {session.Peer.Value}: {disconnectReason}");
            CloseSession(session, disconnectNative: true);
        }
    }

    private PeerSession? EnsureConnectedSession(NativePeerKey key) {
        bool disconnectNative = false;
        PeerSession? session = null;

        lock (connectSync) {
            if (sessionsByTransport.TryGetValue(key, out PeerSession? existing))
                return existing.IsClosed ? null : existing;

            if (Volatile.Read(ref disposed) != 0 || sessionsByTransport.Count >= options.MaximumPeers) {
                disconnectNative = true;
            } else {
                TransportPeer transportPeer = new(key.RemoteId, key.ConnectionId);
                NetworkPeer peer = new(checked((ulong)Interlocked.Increment(ref nextPeer)));
                PeerSession created = new(
                    transportPeer,
                    peer,
                    options.MaximumPacketLength,
                    options.ReliableFragmentLength,
                    options.UnreliableFragmentLength,
                    options.MaximumQueuedSendBytes,
                    poolInboundPayloads);

                if (incoming.Writer.TryWrite(new NetworkEvent(
                        NetworkEventType.Connected,
                        peer,
                        DeliveryMode.Reliable,
                        ReadOnlyMemory<byte>.Empty))) {
                    created.MarkConnectedPublished();
                    sessionsByTransport[key] = created;
                    sessionsByPeer[peer] = created;
                    peers[peer] = transportPeer;
                    session = created;
                } else {
                    created.TryMarkClosed();
                    disconnectNative = true;
                }
            }
        }

        if (disconnectNative)
            Volatile.Read(ref nativeServer)?.Disconnect(key.RemoteId, key.ConnectionId);

        return session;
    }

    private void CloseSession(PeerSession session, bool disconnectNative) {
        if (!session.TryMarkClosed()) return;

        sessionsByTransport.TryRemove(new KeyValuePair<NativePeerKey, PeerSession>(session.Key, session));
        sessionsByPeer.TryRemove(new KeyValuePair<NetworkPeer, PeerSession>(session.Peer, session));
        peers.TryRemove(session.Peer, out _);

        lock (session.SendSync) {
            if (!session.Scheduled) {
                ClearRing(session, ref session.Outgoing);
            } else {
                lock (schedSync) Monitor.Pulse(schedSync);
            }
        }

        lock (session.ReceiveSync)
            session.FrameReader.Clear();

        if (disconnectNative)
            Volatile.Read(ref nativeServer)?.Disconnect(session.TransportPeer.NetworkId, session.TransportPeer.ConnectionId);

        if (session.WasConnected) {
            NetworkEvent disconnected = new(
                NetworkEventType.Disconnected,
                session.Peer,
                DeliveryMode.Unreliable,
                ReadOnlyMemory<byte>.Empty);
            if (!incoming.Writer.TryWrite(disconnected) && !cancellation.IsCancellationRequested)
                _ = WriteDisconnectedAsync(disconnected);
        }
    }

    private void StopSendWorker() {
        Thread? worker = sendThread;
        lock (schedSync) {
            stopping = true;
            Monitor.PulseAll(schedSync);
        }
        if (worker is not null && worker != Thread.CurrentThread)
            worker.Join();
    }

    private void SendLoop() {
        byte[] frameBuffer = ArrayPool<byte>.Shared.Rent(MaxBatchFrames * (SctpBundledLimit + 1));
        long backoffSpinStart = 0;

        try {
            while (true) {
                PeerSession? session = DequeueNextSession(ref backoffSpinStart);
                if (session is null) break;

                lock (session.SendSync)
                    session.Outgoing.DrainTo(ref session.LocalPending);

                bool hitBackoff = false;
                bool failed = false;
                NethernetServer? server = Volatile.Read(ref nativeServer);
                if (server is null || session.IsClosed || Volatile.Read(ref disposed) != 0) {
                    ClearRing(session, ref session.LocalPending);
                } else {
                    hitBackoff = DrainPeer(session, server, ref frameBuffer, out failed);
                    if (failed) ClearRing(session, ref session.LocalPending);
                }

                lock (session.SendSync) {
                    bool closed = stopping || failed || session.IsClosed || Volatile.Read(ref disposed) != 0;
                    if (closed) {
                        ClearRing(session, ref session.LocalPending);
                        ClearRing(session, ref session.Outgoing);
                    }

                    lock (schedSync) {
                        if (!closed && (session.LocalPending.Count > 0 || session.Outgoing.Count > 0)) {
                            if (hitBackoff) {
                                session.RetryAfterTimestamp = Stopwatch.GetTimestamp() + BackoffIntervalTicks;
                                backoffPeers.Add(session);
                            } else {
                                readyPeers.Enqueue(session);
                            }
                        } else {
                            session.Scheduled = false;
                        }
                    }
                }

                if (failed) {
                    Log.Warn($"Closing peer {session.Peer.Value}: native send failed.");
                    CloseSession(session, disconnectNative: true);
                }
            }

            while (true) {
                PeerSession? leftover;
                lock (schedSync) {
                    if (readyPeers.Count > 0) {
                        leftover = readyPeers.Dequeue();
                    } else if (backoffPeers.Count > 0) {
                        leftover = backoffPeers[^1];
                        backoffPeers.RemoveAt(backoffPeers.Count - 1);
                    } else {
                        break;
                    }
                }
                lock (leftover.SendSync) {
                    ClearRing(leftover, ref leftover.LocalPending);
                    ClearRing(leftover, ref leftover.Outgoing);
                    leftover.Scheduled = false;
                }
            }
        } finally {
            ArrayPool<byte>.Shared.Return(frameBuffer);
        }
    }

    private PeerSession? DequeueNextSession(ref long backoffSpinStart) {
        while (true) {
            bool shouldYield = false;
            lock (schedSync) {
                PromoteBackoffLocked();
                if (readyPeers.Count > 0) {
                    backoffSpinStart = 0;
                    return readyPeers.Dequeue();
                }
                if (stopping) return null;

                if (backoffPeers.Count == 0) {
                    backoffSpinStart = 0;
                    Monitor.Wait(schedSync);
                    continue;
                }

                long now = Stopwatch.GetTimestamp();
                if (backoffSpinStart == 0) backoffSpinStart = now;
                if (now - backoffSpinStart < ActiveSpinBudgetTicks) {
                    shouldYield = true;
                } else {
                    Monitor.Wait(schedSync, 1);
                    continue;
                }
            }

            if (shouldYield)
                Thread.Yield();
        }
    }

    private void PromoteBackoffLocked() {
        if (backoffPeers.Count == 0) return;
        long now = Stopwatch.GetTimestamp();
        for (int i = backoffPeers.Count - 1; i >= 0; i--) {
            PeerSession peer = backoffPeers[i];
            if (peer.IsClosed || stopping || peer.RetryAfterTimestamp <= now) {
                backoffPeers.RemoveAt(i);
                readyPeers.Enqueue(peer);
            }
        }
    }

    private unsafe bool DrainPeer(PeerSession session, NethernetServer server, ref byte[] frameBuffer, out bool failed) {
        failed = false;
        int framesSent = 0;
        Span<Bindings.Slice> sliceBuf = stackalloc Bindings.Slice[MaxBatchFrames];
        Span<int> offsetBuf = stackalloc int[MaxBatchFrames];

        while (framesSent < FramesPerPeerTurn && session.LocalPending.Count > 0) {
            if (session.IsClosed || Volatile.Read(ref disposed) != 0)
                return false;

            ref QueuedMessage head = ref session.LocalPending[0];
            if (head.PreFramed) {
                int headFrameLen = head.PayloadLength + 1;

                if (headFrameLen <= SctpBundledLimit && session.LocalPending.Count > 1) {
                    NetherNet.Channel channel = head.Channel;
                    int limit = Math.Min(MaxBatchFrames, Math.Min(session.LocalPending.Count, FramesPerPeerTurn - framesSent));
                    int batchCount = 0;
                    int batchBytes = 0;
                    while (batchCount < limit) {
                        ref QueuedMessage item = ref session.LocalPending[batchCount];
                        int frameLen = item.PayloadLength + 1;
                        if (!item.PreFramed || item.Channel != channel || frameLen > SctpBundledLimit) break;
                        batchBytes += frameLen;
                        batchCount++;
                    }

                    if (batchCount > 1) {
                        EnsureCapacity(ref frameBuffer, batchBytes);
                        int writePos = 0;
                        for (int i = 0; i < batchCount; i++) {
                            ref QueuedMessage item = ref session.LocalPending[i];
                            int frameLen = item.PayloadLength + 1;
                            offsetBuf[i] = writePos;
                            item.Buffer.AsSpan(0, frameLen).CopyTo(frameBuffer.AsSpan(writePos));
                            sliceBuf[i].Length = (nuint)frameLen;
                            writePos += frameLen;
                        }

                        Status batchStatus;
                        int accepted;
                        fixed (byte* basePtr = frameBuffer) {
                            for (int i = 0; i < batchCount; i++)
                                sliceBuf[i].Ptr = basePtr + offsetBuf[i];
                            batchStatus = server.SendBatch(
                                session.TransportPeer.NetworkId,
                                session.TransportPeer.ConnectionId,
                                channel,
                                sliceBuf[..batchCount],
                                out accepted);
                        }

                        for (int i = 0; i < accepted; i++)
                            ReleaseMessage(session, session.LocalPending.Dequeue());
                        framesSent += accepted;

                        if (batchStatus != Status.Ok) {
                            failed = true;
                            return false;
                        }
                        if (accepted < batchCount)
                            return true;
                        continue;
                    }
                }

                Status status = server.Send(
                    session.TransportPeer.NetworkId,
                    session.TransportPeer.ConnectionId,
                    head.Channel,
                    head.Buffer.AsSpan(0, headFrameLen));

                if (status == Status.Ok) {
                    ReleaseMessage(session, session.LocalPending.Dequeue());
                    framesSent++;
                    continue;
                }
                if (status == Status.SendQueueFull) return true;
                failed = true;
                return false;
            }

            while (head.FragmentIndex < head.FragmentCount && framesSent < FramesPerPeerTurn) {
                int batchCount = Math.Min(
                    FragmentBatchFrames,
                    Math.Min(head.FragmentCount - head.FragmentIndex, FramesPerPeerTurn - framesSent));

                if (batchCount > 1) {
                    int batchBytes = 0;
                    for (int i = 0; i < batchCount; i++) {
                        int fragIndex = head.FragmentIndex + i;
                        int fragOffset = fragIndex * head.FragmentLength;
                        batchBytes += Math.Min(head.FragmentLength, head.PayloadLength - fragOffset) + 1;
                    }
                    EnsureCapacity(ref frameBuffer, batchBytes);

                    int writePos = 0;
                    for (int i = 0; i < batchCount; i++) {
                        int fragIndex = head.FragmentIndex + i;
                        int fragOffset = fragIndex * head.FragmentLength;
                        int length = Math.Min(head.FragmentLength, head.PayloadLength - fragOffset);
                        int frameLen = length + 1;
                        offsetBuf[i] = writePos;
                        frameBuffer[writePos] = checked((byte)(head.FragmentCount - 1 - fragIndex));
                        if (length > 0)
                            head.Buffer.AsSpan(head.PayloadOffset + fragOffset, length).CopyTo(frameBuffer.AsSpan(writePos + 1));
                        sliceBuf[i].Length = (nuint)frameLen;
                        writePos += frameLen;
                    }

                    Status batchStatus;
                    int accepted;
                    fixed (byte* basePtr = frameBuffer) {
                        for (int i = 0; i < batchCount; i++)
                            sliceBuf[i].Ptr = basePtr + offsetBuf[i];
                        batchStatus = server.SendBatch(
                            session.TransportPeer.NetworkId,
                            session.TransportPeer.ConnectionId,
                            head.Channel,
                            sliceBuf[..batchCount],
                            out accepted);
                    }

                    head.FragmentIndex += accepted;
                    framesSent += accepted;
                    if (batchStatus != Status.Ok) {
                        failed = true;
                        return false;
                    }
                    if (accepted < batchCount) return true;
                    continue;
                }

                int offset = head.FragmentIndex * head.FragmentLength;
                int singleLength = Math.Min(head.FragmentLength, head.PayloadLength - offset);
                int singleFrameLen = singleLength + 1;
                EnsureCapacity(ref frameBuffer, singleFrameLen);

                frameBuffer[0] = checked((byte)(head.FragmentCount - 1 - head.FragmentIndex));
                if (singleLength > 0)
                    head.Buffer.AsSpan(head.PayloadOffset + offset, singleLength).CopyTo(frameBuffer.AsSpan(1));

                Status status = server.Send(
                    session.TransportPeer.NetworkId,
                    session.TransportPeer.ConnectionId,
                    head.Channel,
                    frameBuffer.AsSpan(0, singleFrameLen));

                if (status == Status.Ok) {
                    head.FragmentIndex++;
                    framesSent++;
                    continue;
                }
                if (status == Status.SendQueueFull) return true;
                failed = true;
                return false;
            }

            if (head.FragmentIndex >= head.FragmentCount)
                ReleaseMessage(session, session.LocalPending.Dequeue());
        }

        return false;
    }

    private static void EnsureCapacity(ref byte[] buffer, int required) {
        if (buffer.Length >= required) return;
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = ArrayPool<byte>.Shared.Rent(required);
    }

    private void ClearRing(PeerSession session, ref MessageRing ring) {
        while (ring.Count > 0)
            ReleaseMessage(session, ring.Dequeue());
    }

    private void ReleaseMessage(PeerSession session, in QueuedMessage message) {
        session.ReleaseQueuedBytes(message.PayloadLength);
        Interlocked.Add(ref queuedSendBytes, -message.PayloadLength);
        Interlocked.Decrement(ref queuedMessageCount);
        if (message.Shared is not null) message.Shared.Release();
        else if (message.Buffer is not null) ArrayPool<byte>.Shared.Return(message.Buffer);
    }

    private bool TryReserveMessageSlot() {
        int current = Volatile.Read(ref queuedMessageCount);
        while (current < MaximumOutgoingMessages) {
            int prev = Interlocked.CompareExchange(ref queuedMessageCount, current + 1, current);
            if (prev == current) return true;
            current = prev;
        }
        return false;
    }

    private bool ReserveGlobalSendBytes(int length) {
        long current = Volatile.Read(ref queuedSendBytes);
        while (current + length <= MaximumTotalQueuedSendBytes) {
            long prev = Interlocked.CompareExchange(ref queuedSendBytes, current + length, current);
            if (prev == current) return true;
            current = prev;
        }
        return false;
    }

    private async Task WriteDisconnectedAsync(NetworkEvent disconnected) {
        try {
            await incoming.Writer.WriteAsync(disconnected, cancellation.Token).ConfigureAwait(false);
        } catch (Exception error) when (error is ChannelClosedException or OperationCanceledException) {
        }
    }

    private async Task DispatchMessagesAsync(Func<NetworkEvent, bool> handler) {
        ChannelReader<NetworkEvent> reader = incoming.Reader;
        CancellationToken token = cancellation.Token;
        try {
            while (await reader.WaitToReadAsync(token).ConfigureAwait(false)) {
                while (reader.TryRead(out NetworkEvent message)) {
                    bool taken = false;
                    try {
                        taken = handler(message);
                    } catch (Exception error) {
                        Log.Error($"Packet handler failed: {error.Message}");
                    } finally {
                        if (!taken && message.PooledBuffer is { } rented)
                            ArrayPool<byte>.Shared.Return(rented);
                    }
                }
            }
        } catch (OperationCanceledException) {
        }
    }

    private static void OnCallbackError(Exception error) =>
        Log.Error($"NetherNet callback error: {error.Message}");

    private static string FormatAddress(IPEndPoint endpoint) {
        if (endpoint.Address.Equals(IPAddress.Any))
            return $"0.0.0.0:{endpoint.Port}";
        if (endpoint.Address.Equals(IPAddress.IPv6Any))
            return $"[::]:{endpoint.Port}";
        return endpoint.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{endpoint.Address}]:{endpoint.Port}"
            : $"{endpoint.Address}:{endpoint.Port}";
    }

    private static string FormatRtcAddress(IPEndPoint httpAddress) {
        if (IPAddress.IsLoopback(httpAddress.Address))
            return httpAddress.AddressFamily == AddressFamily.InterNetworkV6 ? "[::1]:0" : "127.0.0.1:0";
        return httpAddress.AddressFamily == AddressFamily.InterNetworkV6 ? "[::]:0" : "0.0.0.0:0";
    }

    private static void WriteTlsFiles(X509Certificate2 certificate, out string certPath, out string keyPath) {
        using ECDsa? ecdsa = certificate.GetECDsaPrivateKey();
        if (ecdsa is null)
            throw new NotSupportedException("Perseus HTTPS requires an ECDSA (P-256 or P-384) private key certificate.");

        string prefix = Path.Combine(Path.GetTempPath(), $"basalt-nethernet-{Guid.NewGuid():N}");
        certPath = $"{prefix}.crt";
        keyPath = $"{prefix}.key";
        File.WriteAllText(certPath, certificate.ExportCertificatePem());
        File.WriteAllText(keyPath, ecdsa.ExportPkcs8PrivateKeyPem());
    }

    private static void DeleteTempFile(string? path) {
        if (path is null) return;
        try {
            if (File.Exists(path)) File.Delete(path);
        } catch {
        }
    }

    private static ulong RandomNetworkId() {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
