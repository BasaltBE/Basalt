using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using BasaltBE.Network.Connections;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using DataChannelDotnet;
using DataChannelDotnet.Bindings;
using DataChannelDotnet.Data;
using DataChannelDotnet.Impl;

namespace BasaltBE.Network;

public sealed class NetworkClient : IAsyncDisposable {
    private static readonly HttpClient SharedHttp = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient http;
    private readonly bool ownsHttp;
    private readonly NetworkClientOptions options;
    private readonly Channel<NetworkEvent> incoming;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ulong networkId = RandomNetworkId();
    private NethernetConnection? connection;
    private Task? monitor;
    private int queuedPayloads;
    private int connected;
    private int disposed;

    public NetworkClient(NetworkClientOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.SignalingUri);
        if (!options.SignalingUri.IsAbsoluteUri ||
            options.SignalingUri.Scheme is not ("http" or "https") ||
            options.MaximumQueuedMessages < 1 || options.MaximumQueuedMessages == int.MaxValue ||
            options.MaximumSdpLength < 1 ||
            options.MaximumPacketLength < 1 || options.ReliableFragmentLength is < 1 or > 262_143 ||
            options.UnreliableFragmentLength is < 1 or > 262_143 || options.NegotiationTimeout <= TimeSpan.Zero ||
            options.RequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
        this.options = options;
        if (options.ServerCertificateCustomValidationCallback is { } validator) {
            http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = validator }) { Timeout = Timeout.InfiniteTimeSpan };
            ownsHttp = true;
        } else {
            http = SharedHttp;
        }
        incoming = Channel.CreateBounded<NetworkEvent>(new BoundedChannelOptions(options.MaximumQueuedMessages + 1) {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });
    }

    public bool Connected => Volatile.Read(ref connected) == 1;

    public async Task ConnectAsync(CancellationToken cancellationToken = default, Func<string, string>? addIdentityAssertion = null) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.CompareExchange(ref connected, -1, 0) != 0) throw new InvalidOperationException("NetherNet client has already connected.");

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        linked.CancelAfter(options.NegotiationTimeout);
        IRtcPeerConnection? transport = null;
        NethernetConnection? dataConnection = null;
        try {
            if (options.ClientVersion is not null && options.ProtocolVersion is not null && options.Platform is not null) {
                UriBuilder discoveryUri = new(options.SignalingUri) {
                    Path = "v1/join",
                    Query = $"version={Uri.EscapeDataString(options.ClientVersion)}&protocol={options.ProtocolVersion.Value.ToString(CultureInfo.InvariantCulture)}&platform={options.Platform.Value.ToString(CultureInfo.InvariantCulture)}&id={networkId.ToString(CultureInfo.InvariantCulture)}",
                    Fragment = ""
                };
                using HttpResponseMessage discovery = await http.GetAsync(discoveryUri.Uri, linked.Token).ConfigureAwait(false);
                if (!discovery.IsSuccessStatusCode)
                    throw new HttpRequestException($"NetherNet discovery failed with HTTP {(int)discovery.StatusCode}.");
            }

            UriBuilder signalingUri = new(options.SignalingUri) {
                Path = "v1/join",
                Query = "",
                Fragment = ""
            };
            using CancellationTokenSource requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
            requestTimeout.CancelAfter(options.RequestTimeout);
            using HttpResponseMessage capability = await http.GetAsync(signalingUri.Uri, requestTimeout.Token).ConfigureAwait(false);
            if (!capability.IsSuccessStatusCode)
                throw new HttpRequestException($"NetherNet signaling capability check failed with HTTP {(int)capability.StatusCode}.");

            transport = new RtcPeerConnection(new RtcPeerConfiguration { IceServers = [] });
            dataConnection = new NethernetConnection(
                transport,
                options.MaximumPacketLength,
                options.ReliableFragmentLength,
                options.UnreliableFragmentLength
            );
            connection = dataConnection;
            IPAddress? address = await ResolveAddressAsync(options.SignalingUri.Host, linked.Token).ConfigureAwait(false);
            dataConnection.SetPeer(new TransportPeer(networkId, 0, address));
            dataConnection.MessageHandler = message => {
                if (Interlocked.Increment(ref queuedPayloads) > options.MaximumQueuedMessages) {
                    Interlocked.Decrement(ref queuedPayloads);
                    dataConnection.Close(new IOException("NetherNet client receive queue is full."));
                    return;
                }

                NetworkEvent networkEvent = new(NetworkEventType.Payload, default, message.Delivery, message.Payload);
                if (!incoming.Writer.TryWrite(networkEvent)) {
                    Interlocked.Decrement(ref queuedPayloads);
                    dataConnection.Close(new IOException("NetherNet client receive queue is full."));
                }
            };

            dataConnection.Attach(transport.CreateDataChannel(new RtcCreateDataChannelArgs {
                Label = NethernetConnection.ReliableChannelLabel
            }));
            dataConnection.Attach(transport.CreateDataChannel(new RtcCreateDataChannelArgs {
                Label = NethernetConnection.UnreliableChannelLabel,
                Unordered = true,
                Unreliable = true,
                MaxRetransmits = 0
            }));
            await WaitForIceAsync(transport, linked.Token).ConfigureAwait(false);
            string localSdp = transport.LocalDescription ?? throw new IOException("NetherNet SDP offer is missing.");
            if (addIdentityAssertion is not null)
                localSdp = addIdentityAssertion(localSdp);
            if (Encoding.UTF8.GetByteCount(localSdp) > options.MaximumSdpLength)
                throw new InvalidDataException("NetherNet SDP offer exceeds the configured size limit.");

            signalingUri = new UriBuilder(options.SignalingUri) {
                Path = $"v1/join/{networkId.ToString(CultureInfo.InvariantCulture)}",
                Query = "",
                Fragment = ""
            };
            using HttpRequestMessage request = new(HttpMethod.Post, signalingUri.Uri) {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(localSdp))
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/sdp");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/sdp"));
            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException($"NetherNet signaling failed with HTTP {(int)response.StatusCode}.");
            byte[] answerBytes = await ReadBoundedAsync(response.Content, options.MaximumSdpLength, requestTimeout.Token).ConfigureAwait(false);
            if (answerBytes.Length == 0 || answerBytes.Length > options.MaximumSdpLength)
                throw new InvalidDataException("NetherNet SDP answer length is invalid.");
            string answerSdp = Encoding.UTF8.GetString(answerBytes);
            if (int.TryParse(answerSdp.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int failureReason)) {
                throw new InvalidDataException($"NetherNet signaling was rejected with response code {failureReason}.");
            }
            int identityStart = answerSdp.IndexOf("a=identity:", StringComparison.Ordinal);
            if (identityStart >= 0) {
                int identityEnd = answerSdp.IndexOfAny(['\r', '\n'], identityStart);
                answerSdp = identityEnd < 0
                    ? answerSdp[..identityStart]
                    : answerSdp.Remove(identityStart, identityEnd - identityStart);
            }
            transport.SetRemoteDescription(new RtcDescription { Type = RtcDescriptionType.Answer, Sdp = answerSdp });

            await dataConnection.ChannelsReady.WaitAsync(linked.Token).ConfigureAwait(false);
            if (Volatile.Read(ref disposed) != 0) throw new ObjectDisposedException(nameof(NetworkClient));
            Volatile.Write(ref connected, 1);
            monitor = MonitorConnectionAsync(dataConnection);
        } catch {
            Volatile.Write(ref connected, 0);
            if (dataConnection is not null)
                await dataConnection.DisposeAsync().ConfigureAwait(false);
            else
                transport?.Dispose();
            connection = null;
            throw;
        }
    }

    public ValueTask<NetworkEvent> ReceiveAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        if (incoming.Reader.TryRead(out NetworkEvent message)) {
            if (message.Type == NetworkEventType.Payload) Interlocked.Decrement(ref queuedPayloads);
            return ValueTask.FromResult(message);
        }

        return ReceivePendingAsync(cancellationToken);
    }

    private async ValueTask<NetworkEvent> ReceivePendingAsync(CancellationToken cancellationToken) {
        NetworkEvent message = await incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (message.Type == NetworkEventType.Payload) Interlocked.Decrement(ref queuedPayloads);
        return message;
    }

    public ValueTask SendAsync(
        ReadOnlyMemory<byte> payload,
        DeliveryMode reliability = DeliveryMode.Reliable,
        CancellationToken cancellationToken = default
    ) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (!Connected || connection is null) throw new InvalidOperationException("NetherNet client is not connected.");
        return connection.SendAsync(payload, reliability, cancellationToken);
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Volatile.Write(ref connected, 0);
        lifetime.Cancel();
        if (connection is not null) await connection.DisposeAsync().ConfigureAwait(false);
        if (monitor is not null) {
            try { await monitor.ConfigureAwait(false); } catch (Exception error) when (error is IOException or ObjectDisposedException) { }
        }
        incoming.Writer.TryComplete();
        if (ownsHttp) http.Dispose();
        lifetime.Dispose();
    }

    private async Task MonitorConnectionAsync(NethernetConnection dataConnection) {
        Exception? error = await dataConnection.Completion.ConfigureAwait(false);
        Volatile.Write(ref connected, 0);
        try {
            await incoming.Writer.WriteAsync(new NetworkEvent(NetworkEventType.Disconnected, default,
                DeliveryMode.Unreliable, ReadOnlyMemory<byte>.Empty)).ConfigureAwait(false);
        } catch (ChannelClosedException) { }

        try {
            await dataConnection.DisposeAsync().ConfigureAwait(false);
        } finally {
            if (error is not null and not ObjectDisposedException)
                incoming.Writer.TryComplete(error);
            else
                incoming.Writer.TryComplete();
        }
    }

    private static async Task WaitForIceAsync(IRtcPeerConnection peer, CancellationToken cancellationToken) {
        if (peer.GatheringState == rtcGatheringState.RTC_GATHERING_COMPLETE) return;
        TaskCompletionSource<bool> gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void StateChanged(IRtcPeerConnection _, rtcGatheringState state) {
            if (state == rtcGatheringState.RTC_GATHERING_COMPLETE) gathered.TrySetResult(true);
        }
        peer.OnGatheringStateChange += StateChanged;
        try {
            if (peer.GatheringState == rtcGatheringState.RTC_GATHERING_COMPLETE) return;
            await gathered.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        } finally { peer.OnGatheringStateChange -= StateChanged; }
    }

    private static async ValueTask<IPAddress?> ResolveAddressAsync(string host, CancellationToken cancellationToken) {
        if (IPAddress.TryParse(host, out IPAddress? address)) return address;
        try { return (await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false)).FirstOrDefault(); } catch (SocketException) { return null; }
    }

    private static ulong RandomNetworkId() {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int maximumLength, CancellationToken cancellationToken) {
        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using MemoryStream output = new(Math.Min(maximumLength, 16 * 1024));
        byte[] buffer = GC.AllocateUninitializedArray<byte>(16 * 1024);
        while (true) {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) return output.ToArray();
            if (output.Length + read > maximumLength) throw new InvalidDataException("NetherNet SDP answer exceeds the configured size limit.");
            output.Write(buffer, 0, read);
        }
    }
}
