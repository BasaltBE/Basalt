using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Threading.Channels;
using BasaltBE.Logging;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Packets;
using BasaltBE.Network.Types;
using DataChannelDotnet;
using DataChannelDotnet.Data;
using DataChannelDotnet.Impl;

namespace BasaltBE.Network.Discovery;

internal sealed class LanDiscovery : IAsyncDisposable {
    private static readonly ScopedLogger Log = Logger.Scoped("Discovery");
    private readonly NetworkServerOptions options;
    private readonly IServerIdentity identity;
    private readonly Func<TransportPeer, Connections.NethernetConnection, ValueTask> accepted;
    private readonly Socket socket;
    private readonly Channel<(DiscoveryPacket Packet, IPEndPoint Address)> packets;
    private readonly ConcurrentDictionary<ulong, IPEndPoint> addresses = new();
    private readonly ConcurrentDictionary<(ulong NetworkId, ulong ConnectionId), IRtcPeerConnection> peers = new();
    private readonly ConcurrentDictionary<long, Task> offerTasks = new();
    private readonly SemaphoreSlim offerCapacity;
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task receiveTask;
    private readonly Task processTask;
    private long nextOffer;

    public LanDiscovery(NetworkServerOptions options, IServerIdentity identity, ulong networkId, Func<TransportPeer, Connections.NethernetConnection, ValueTask> accepted) {
        this.options = options;
        this.identity = identity;
        this.accepted = accepted;
        NetworkId = networkId;
        offerCapacity = new SemaphoreSlim(options.MaximumPeers, options.MaximumPeers);
        socket = new Socket(options.DiscoveryAddress.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
        socket.Bind(options.DiscoveryAddress);
        packets = Channel.CreateBounded<(DiscoveryPacket, IPEndPoint)>(new BoundedChannelOptions(256) {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = true
        });
        receiveTask = ReceiveAsync(cancellation.Token);
        processTask = ProcessAsync(cancellation.Token);
    }

    public ulong NetworkId { get; }

    public async ValueTask DisposeAsync() {
        cancellation.Cancel();
        socket.Dispose();
        packets.Writer.TryComplete();
        try {
            await Task.WhenAll(receiveTask, processTask).ConfigureAwait(false);
        } catch (Exception error) when (error is SocketException or ObjectDisposedException or OperationCanceledException) { }

        await Task.WhenAll(offerTasks.Values).ConfigureAwait(false);
        offerCapacity.Dispose();
        cancellation.Dispose();
    }

    private async Task ReceiveAsync(CancellationToken cancellationToken) {
        byte[] buffer = GC.AllocateUninitializedArray<byte>(DiscoveryPacket.MaximumDatagramLength);
        EndPoint sender = options.DiscoveryAddress.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
        while (!cancellationToken.IsCancellationRequested) {
            try {
                SocketReceiveFromResult result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, sender, cancellationToken).ConfigureAwait(false);
                if (result.RemoteEndPoint is not IPEndPoint address ||
                    DiscoveryPacket.Decode(buffer.AsSpan(0, result.ReceivedBytes), options.ApplicationId) is not { } packet)
                    continue;
                if (packet.SenderId != 0) addresses[packet.SenderId] = address;
                packets.Writer.TryWrite((packet, address));
            } catch (SocketException) when (!cancellationToken.IsCancellationRequested) {
                await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken).ConfigureAwait(false);
            } catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested) { return; }
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken) {
        await foreach ((DiscoveryPacket packet, IPEndPoint address) in packets.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false)) {
            if (packet.SenderId == NetworkId) continue;
            if (packet.Type == DiscoveryPacketType.Request) {
                byte[] data = options.Advertisement.Encode();
                await SendPacketAsync(new DiscoveryPacket(DiscoveryPacketType.Response, NetworkId, 0, data), address, cancellationToken).ConfigureAwait(false);
            } else if (packet.Type == DiscoveryPacketType.Message && packet.RecipientId == NetworkId &&
                       packet.Data.Length > 0 && !packet.Data.AsSpan().SequenceEqual("Ping"u8)) {
                if (NethernetSignal.TryDecode(packet.Data, packet.SenderId.ToString(CultureInfo.InvariantCulture), out NethernetSignal signal)) {
                    if (signal.Type == "CONNECTREQUEST") {
                        if (!offerCapacity.Wait(0)) {
                            await SendSignalAsync("CONNECTERROR", signal.ConnectionId, "1", packet.SenderId, address, cancellationToken).ConfigureAwait(false);
                            continue;
                        }

                        long id = Interlocked.Increment(ref nextOffer);
                        Task task = AcceptOfferWithinCapacityAsync(signal, packet.SenderId, address, cancellationToken);
                        offerTasks[id] = task;
                        _ = task.ContinueWith(completedTask => offerTasks.TryRemove(id, out Task? removed), CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    } else if (signal.Type == "CANDIDATEADD" && peers.TryGetValue((packet.SenderId, signal.ConnectionId), out IRtcPeerConnection? peer))
                        peer.AddRemoteCandidate(new RtcCandidate { Content = signal.Data, Mid = "0" });
                    else if (signal.Type == "CONNECTERROR" && peers.TryRemove((packet.SenderId, signal.ConnectionId), out IRtcPeerConnection? failedPeer))
                        failedPeer.Dispose();
                }
            }
        }
    }

    private async Task AcceptOfferWithinCapacityAsync(NethernetSignal signal, ulong remoteId, IPEndPoint address, CancellationToken cancellationToken) {
        try {
            await AcceptOfferAsync(signal, remoteId, address, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        } catch (Exception error) {
            Log.Error($"LAN offer from {remoteId} failed: {error.Message}");
        } finally {
            offerCapacity.Release();
        }
    }

    private async Task AcceptOfferAsync(NethernetSignal signal, ulong remoteId, IPEndPoint address, CancellationToken cancellationToken) {
        if (signal.Data.Length == 0 || signal.Data.Length > 8192 || !signal.Data.StartsWith("v=0", StringComparison.Ordinal)) {
            await SendSignalAsync("CONNECTERROR", signal.ConnectionId, "1", remoteId, address, cancellationToken).ConfigureAwait(false);
            return;
        }
        IRtcPeerConnection transport = new RtcPeerConnection(new RtcPeerConfiguration { IceServers = [] });
        Connections.NethernetConnection connection = new(
            transport,
            options.MaximumPacketLength,
            options.ReliableFragmentLength,
            options.UnreliableFragmentLength,
            options.MaximumQueuedSendBytes
        );
        (ulong NetworkId, ulong ConnectionId) key = (remoteId, signal.ConnectionId);
        peers[key] = transport;
        transport.OnCandidateSafe += (peerConnection, candidate) => {
            if (!string.IsNullOrEmpty(candidate.Content))
                _ = SendSignalAsync("CANDIDATEADD", signal.ConnectionId, candidate.Content, remoteId, address, cancellationToken);
        };
        try {
            TaskCompletionSource<RtcDescription> localDescription = new(TaskCreationOptions.RunContinuationsAsynchronously);
            transport.OnLocalDescriptionSafe += (_, description) => localDescription.TrySetResult(description);
            transport.SetRemoteDescription(new RtcDescription { Type = RtcDescriptionType.Offer, Sdp = signal.Data });
            string answer = (await localDescription.Task.WaitAsync(cancellationToken).ConfigureAwait(false)).Sdp;
            answer = StripCandidates(answer);
            answer = identity.AddAssertion(answer);
            connection.SetPeer(new TransportPeer(remoteId, signal.ConnectionId, address.Address));
            await accepted(connection.Peer, connection).ConfigureAwait(false);
            await SendSignalAsync("CONNECTRESPONSE", signal.ConnectionId, answer, remoteId, address, cancellationToken).ConfigureAwait(false);
            _ = connection.Completion.ContinueWith(completed => { peers.TryRemove(key, out IRtcPeerConnection? removed); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        } catch {
            peers.TryRemove(key, out _);
            await connection.DisposeAsync().ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested) {
                try {
                    await SendSignalAsync("CONNECTERROR", signal.ConnectionId, "1", remoteId, address, cancellationToken).ConfigureAwait(false);
                } catch (OperationCanceledException) { }
            }
        }
    }

    private async ValueTask SendSignalAsync(string type, ulong connectionId, string data, ulong recipient, IPEndPoint address, CancellationToken cancellationToken) {
        byte[] payload = Encoding.UTF8.GetBytes($"{type} {connectionId.ToString(CultureInfo.InvariantCulture)} {data}");
        await SendPacketAsync(new DiscoveryPacket(DiscoveryPacketType.Message, NetworkId, recipient, payload), address, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SendPacketAsync(DiscoveryPacket packet, IPEndPoint address, CancellationToken cancellationToken) {
        byte[] datagram = packet.Encode(options.ApplicationId);
        await socket.SendToAsync(datagram, SocketFlags.None, address, cancellationToken).ConfigureAwait(false);
    }

    private static string StripCandidates(string sdp) {
        StringBuilder result = new(sdp.Length);
        using StringReader lines = new(sdp);
        while (lines.ReadLine() is { } line)
            if (!line.StartsWith("a=candidate:", StringComparison.Ordinal) && line != "a=end-of-candidates") result.Append(line).Append("\r\n");
        return result.ToString();
    }

}
