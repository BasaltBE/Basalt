using System.Buffers;
using System.Security.Cryptography;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using BasaltBE.Logging;
using DataChannelDotnet;
using DataChannelDotnet.Bindings;
using DataChannelDotnet.Data;

namespace BasaltBE.Network.Connections;

internal sealed class NethernetConnection : IAsyncDisposable {
    private static readonly ScopedLogger Log = Logger.Scoped("NetherNet");
    public const string ReliableChannelLabel = "ReliableDataChannel";
    public const string UnreliableChannelLabel = "UnreliableDataChannel";

    private readonly IRtcPeerConnection peer;
    private readonly int maximumPacketLength;
    private readonly int reliableFragmentLength;
    private readonly int unreliableFragmentLength;
    private readonly int maximumQueuedSendBytes;
    private readonly Lock receiveSync = new();
    private readonly SemaphoreSlim sendLock = new(1, 1);
    private NethernetFrameReader frameReader;
    private IRtcDataChannel? reliable;
    private IRtcDataChannel? unreliable;
    private int channelCount;
    private int closed;
    private int disposed;
    private long queuedSendBytes;
    private readonly TaskCompletionSource<bool> channelsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Exception?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal NethernetConnection(
        IRtcPeerConnection peer,
        int maximumPacketLength,
        int reliableFragmentLength,
        int unreliableFragmentLength,
        int maximumQueuedSendBytes = 16 * 1024 * 1024
    ) {
        this.peer = peer;
        Peer = default;
        this.maximumPacketLength = maximumPacketLength;
        this.reliableFragmentLength = reliableFragmentLength;
        this.unreliableFragmentLength = unreliableFragmentLength;
        this.maximumQueuedSendBytes = maximumQueuedSendBytes;
        frameReader = new NethernetFrameReader(maximumPacketLength, reliableFragmentLength, unreliableFragmentLength);
        peer.OnDataChannel += (_, channel) => Attach(channel);
        peer.OnConnectionStateChange += (_, state) => {
            if (state == rtcState.RTC_FAILED) End(new IOException("WebRTC peer connection failed."));
            else if (state is rtcState.RTC_CLOSED or rtcState.RTC_DISCONNECTED) End(null);
        };
    }

    internal Task ChannelsReady => channelsReady.Task;
    internal Task<Exception?> Completion => completion.Task;

    internal ulong QueuedSendBytes => (ulong)Math.Max(0, Volatile.Read(ref queuedSendBytes));

    internal bool ReserveQueuedSendBytes(int length) {
        long current = Volatile.Read(ref queuedSendBytes);
        while (current + length <= maximumQueuedSendBytes) {
            long reserved = Interlocked.CompareExchange(ref queuedSendBytes, current + length, current);
            if (reserved == current) return true;
            current = reserved;
        }

        return false;
    }

    internal void ReleaseQueuedSendBytes(int length) => Interlocked.Add(ref queuedSendBytes, -length);

    internal Action<TransportMessage>? MessageHandler { get; set; }
    internal void Close(Exception error) => End(error);

    public async ValueTask SendAsync(ReadOnlyMemory<byte> payload, DeliveryMode reliability, CancellationToken cancellationToken = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref closed) != 0, this);
        int fragmentLength = reliability == DeliveryMode.Reliable ? reliableFragmentLength : unreliableFragmentLength;
        IRtcDataChannel channel = reliability == DeliveryMode.Reliable ? reliable! : unreliable!;
        int fragmentCount = Math.Max(1, 1 + (payload.Length - 1) / fragmentLength);
        if (payload.Length > maximumPacketLength || fragmentCount > 256 ||
            (reliability == DeliveryMode.Unreliable && fragmentCount != 1))
            throw new ArgumentOutOfRangeException(nameof(payload), "The message exceeds the NetherNet framing limit.");

        await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        byte[]? frame = null;
        int frameLength = Math.Min(fragmentLength, payload.Length) + 1;
        try {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref closed) != 0, this);
            frame = ArrayPool<byte>.Shared.Rent(frameLength);
            int offset = 0;
            do {
                int length = Math.Min(fragmentLength, payload.Length - offset);
                frame[0] = checked((byte)(fragmentCount - 1 - offset / fragmentLength));
                payload.Span.Slice(offset, length).CopyTo(frame.AsSpan(1));
                if (!channel.IsOpen) throw new IOException("NetherNet data channel is closed.");
                channel.Send(frame.AsSpan(0, length + 1));
                offset += length;
            } while (offset < payload.Length);
        } finally {
            if (frame is not null) {
                CryptographicOperations.ZeroMemory(frame.AsSpan(0, frameLength));
                ArrayPool<byte>.Shared.Return(frame);
            }
            sendLock.Release();
        }
    }

    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return ValueTask.CompletedTask;
        End(new ObjectDisposedException(nameof(NethernetConnection)));
        peer.Dispose();
        return ValueTask.CompletedTask;
    }

    internal void Attach(IRtcDataChannel channel) {
        if (channel.Label is not (ReliableChannelLabel or UnreliableChannelLabel)) {
            End(new InvalidDataException($"Unknown NetherNet data channel: {channel.Label}"));
            return;
        }
        bool isReliable = channel.Label == ReliableChannelLabel;
        ref IRtcDataChannel? target = ref (isReliable ? ref reliable : ref unreliable);
        if (Interlocked.CompareExchange(ref target, channel, null) is not null) {
            End(new InvalidDataException("Duplicate NetherNet data channel."));
            return;
        }

        int opened = 0;
        void Opened() {
            if (Interlocked.Exchange(ref opened, 1) == 0 && Interlocked.Increment(ref channelCount) == 2)
                channelsReady.TrySetResult(true);
        }
        channel.OnOpen += _ => Opened();
        if (channel.IsOpen) Opened();
        channel.OnBinaryReceivedSafe += (dataChannel, data) => {
            Log.Debug($"Data-channel frame from {Peer.NetworkId}/{Peer.ConnectionId}: {dataChannel.Label}, {data.Data.Length} bytes");
            try {
                ReceiveFrame(data.Data, isReliable);
            } catch (Exception error) {
                Log.Error($"Frame processing failed for {Peer.NetworkId}/{Peer.ConnectionId}: {error.Message}");
                End(error);
            }
        };
        channel.OnClose += _ => End(null);
        channel.OnError += (_, error) => End(new IOException(error));
    }

    private void ReceiveFrame(ReadOnlySpan<byte> frame, bool isReliable) {
        lock (receiveSync) {
            if (Volatile.Read(ref closed) != 0) return;

            if (frameReader.Read(frame, isReliable, Peer) is { } message)
                MessageHandler?.Invoke(message);
        }
    }

    internal void SetPeer(TransportPeer value) => Peer = value;

    internal TransportPeer Peer { get; private set; }

    private void End(Exception? error) {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        lock (receiveSync) {
            frameReader.Clear();
        }

        channelsReady.TrySetException(error ?? new IOException("Connection closed before both data channels opened."));
        completion.TrySetResult(error);
    }
}
