using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Basalt.Binary;
using BasaltBE.Client.Auth;
using BasaltBE.Client.Events;
using BasaltBE.Client.Login;
using BasaltBE.Client.Network.Handlers;
using BasaltBE.Network;
using BasaltBE.Network.Enums;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using Snappier;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Client;

public sealed class BedrockClient : IAsyncDisposable {
    #region Fields

    private readonly BedrockClientOptions options;
    private readonly HttpClient authenticationHttp = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly BedrockAuthenticator authenticator;
    private readonly NetworkClient transport;
    private readonly CancellationTokenSource lifetime = new();
    internal readonly TaskCompletionSource SpawnCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<DataPacket> outgoingPackets = new();
    private readonly SemaphoreSlim packetDispatch = new(1, 1);
    private readonly MemoryStream compressedBatch = new();
    private readonly NetworkSettingsHandler networkSettingsHandler;
    internal BedrockNetworkSettings? Compression;
    private Task? receiveTask;
    private int connected;
    private int disposed;

    #endregion

    #region Public API

    public BedrockAccount Account;
    public BedrockNetworkSettings NetworkSettings;
    public readonly EventEmitter Events = new();
    public StartGamePacket StartGame = new();
    public int ChunkRadius;
    public bool Spawned;

    public BedrockClient(BedrockClientOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.ServerUri);
        if (options.ProtocolVersion < 0 || options.ServerUri.Scheme is not ("http" or "https"))
            throw new ArgumentOutOfRangeException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.AuthenticationCachePath))
            throw new ArgumentException("Authentication cache path is required.", nameof(options));

        this.options = options;
        authenticator = new BedrockAuthenticator(authenticationHttp);
        transport = new NetworkClient(new NetworkClientOptions {
            SignalingUri = options.ServerUri,
            ClientVersion = Protocol.BedrockProtocol.MinecraftVersion,
            ProtocolVersion = options.ProtocolVersion,
            Platform = 8
        });

        networkSettingsHandler = new NetworkSettingsHandler(this, options.ProtocolVersion);
        Events.Subscribe(PacketEvents.NetworkSettings, networkSettingsHandler.Handle);
        Events.Subscribe(PacketEvents.PlayStatus, new PlayStatusHandler(this).Handle);
        Events.Subscribe(PacketEvents.ResourcePacksInfo, new ResourcePacksInfoHandler(this).Handle);
        Events.Subscribe(PacketEvents.ResourcePackStack, new ResourcePackStackHandler(this).Handle);
        Events.Subscribe(PacketEvents.StartGame, new StartGameHandler(this).Handle);
        Events.Subscribe(PacketEvents.ChunkRadiusUpdated, new ChunkRadiusUpdatedHandler(this).Handle);
        Events.Subscribe(PacketEvents.ServerToClientHandshake, new ServerToClientHandshakeHandler(this).Handle);
        Events.Subscribe(PacketEvents.Disconnect, new DisconnectHandler().Handle);
    }

    public async Task<BedrockNetworkSettings> ConnectAsync(
        Action<MicrosoftDeviceCode> showDeviceCode,
        CancellationToken cancellationToken = default
    ) {
        ArgumentNullException.ThrowIfNull(showDeviceCode);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.CompareExchange(ref connected, -1, 0) != 0) {
            throw new InvalidOperationException("Bedrock client has already connected.");
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetime.Token
        );
        try {
            BedrockAuthentication authentication = await authenticator.AuthenticateAsync(
                options.AuthenticationCachePath,
                options.ServerUri,
                showDeviceCode,
                linked.Token
            ).ConfigureAwait(false);
            Account = authentication.Account;
            networkSettingsHandler.SetAuthentication(authentication.IdentityToken, authentication.ClientToken);

            await transport.ConnectAsync(
                linked.Token,
                offer => BedrockNethernetIdentity.AddAssertion(
                    offer,
                    authentication.IdentityToken,
                    authentication.PrivateKey
                )
            ).ConfigureAwait(false);
            await SendPacketAsync(
                new RequestNetworkSettingsPacket { ClientNetworkVersion = options.ProtocolVersion },
                linked.Token
            ).ConfigureAwait(false);
            receiveTask = ReceivePacketsAsync(lifetime.Token);

            Task completed = await Task.WhenAny(SpawnCompletion.Task, receiveTask).ConfigureAwait(false);
            if (completed == receiveTask) {
                await receiveTask.ConfigureAwait(false);
                throw new IOException("Bedrock connection closed before the player spawned.");
            }

            await SpawnCompletion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            await packetDispatch.WaitAsync(linked.Token).ConfigureAwait(false);
            packetDispatch.Release();
            Volatile.Write(ref connected, 1);
            return NetworkSettings;
        }
        catch {
            Volatile.Write(ref connected, 2);
            lifetime.Cancel();
            throw;
        }
    }

    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) {
            return;
        }

        lifetime.Cancel();
        try {
            if (receiveTask is not null) {
                await receiveTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally {
            await transport.DisposeAsync().ConfigureAwait(false);
            authenticationHttp.Dispose();
            lifetime.Dispose();
            packetDispatch.Dispose();
            compressedBatch.Dispose();
        }
    }

    internal void QueuePacket(DataPacket packet) => outgoingPackets.Enqueue(packet);

    #endregion

    #region Network receive and send

    private async Task ReceivePacketsAsync(CancellationToken cancellationToken) {
        while (true) {
            NetworkEvent message = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            if (message.Type == NetworkEventType.Disconnected) {
                return;
            }

            if (message.Type != NetworkEventType.Payload || message.Payload.IsEmpty) {
                continue;
            }

            byte[]? decompressed = null;
            try {
                ReadOnlyMemory<byte> batch;
                if (Compression is null) batch = message.Payload;
                else {
                    (batch, decompressed) = DecompressBatch(message.Payload);
                }

                await DispatchPacketsAsync(batch, cancellationToken).ConfigureAwait(false);
            } finally {
                if (decompressed is not null) ArrayPool<byte>.Shared.Return(decompressed, clearArray: true);
            }
        }
    }

    private async Task DispatchPacketsAsync(ReadOnlyMemory<byte> batch, CancellationToken cancellationToken) {
        int offset = 0;
        while (offset < batch.Length) {
            BinaryReader lengthReader = new(batch.Span, ref offset);
            uint packetLength = lengthReader.ReadVarUInt();
            if (packetLength == 0 || packetLength > lengthReader.Remaining) {
                throw new InvalidDataException("Bedrock packet length is invalid.");
            }

            int packetEnd = checked(offset + (int)packetLength);
            BinaryReader packetReader = new(batch.Span[..packetEnd], ref offset);
            uint packetId = packetReader.ReadVarUInt();
            ReadOnlyMemory<byte> packetPayload = batch[offset..packetEnd];
            await packetDispatch.WaitAsync(cancellationToken).ConfigureAwait(false);
            try {
                Events.Emit(packetId, packetPayload.Span);
                while (outgoingPackets.TryDequeue(out DataPacket? outgoingPacket)) {
                    await SendPacketAsync(outgoingPacket, cancellationToken).ConfigureAwait(false);
                }
            }
            finally {
                packetDispatch.Release();
            }

            offset = packetEnd;
        }
    }

    private async ValueTask SendPacketAsync(DataPacket packet, CancellationToken cancellationToken) {
        PacketIdAttribute attribute = packet.GetType().GetCustomAttribute<PacketIdAttribute>()
            ?? throw new InvalidOperationException($"{packet.GetType().Name} has no packet ID.");
        int capacity = packet is LoginPacket login ? checked(login.ConnectionRequest.Length + 16) : 64;
        using BinaryStream packetStream = BinaryStream.Rent(capacity);
        using BinaryStream batchStream = BinaryStream.Rent(capacity + 6);

        BinaryWriter packetWriter = packetStream.GetWriter();
        packetWriter.WriteVarUInt((uint)attribute.Id);
        packet.Serialize(ref packetWriter);

        BedrockNetworkSettings? settings = Compression;
        BinaryWriter batchWriter = batchStream.GetWriter();
        if (settings is not null) batchWriter.WriteUInt8(unchecked((byte)PacketCompressionAlgorithm.None));
        batchWriter.WriteVarUInt((uint)packetStream.Offset);
        batchWriter.WriteBytes(packetStream.Buffer.Span[..packetStream.Offset]);
        ReadOnlyMemory<byte> batch = batchStream.Buffer[..batchStream.Offset];

        byte[]? snappyBuffer = null;
        try {
            if (settings is { CompressionAlgorithm: PacketCompressionAlgorithm.Snappy } snappy &&
                batch.Length - 1 >= snappy.CompressionThreshold) {
                ReadOnlySpan<byte> raw = batch.Span[1..];
                int maxLen = checked(1 + Snappy.GetMaxCompressedLength(raw.Length));
                snappyBuffer = ArrayPool<byte>.Shared.Rent(maxLen);
                int written = Snappy.Compress(raw, snappyBuffer.AsSpan(1, maxLen - 1));
                if (written > 0 && written < raw.Length) {
                    snappyBuffer[0] = (byte)PacketCompressionAlgorithm.Snappy;
                    batch = snappyBuffer.AsMemory(0, written + 1);
                }
            } else if (settings is { CompressionAlgorithm: PacketCompressionAlgorithm.ZLib } compression &&
                batch.Length - 1 >= compression.CompressionThreshold) {
                compressedBatch.WriteByte((byte)PacketCompressionAlgorithm.ZLib);
                using (DeflateStream deflate = new(compressedBatch, CompressionLevel.Fastest, true))
                    deflate.Write(batch.Span[1..]);
                batch = compressedBatch.GetBuffer().AsMemory(0, checked((int)compressedBatch.Length));
            }

            await transport.SendAsync(batch, DeliveryMode.Reliable, cancellationToken).ConfigureAwait(false);
        } finally {
            if (snappyBuffer is not null)
                ArrayPool<byte>.Shared.Return(snappyBuffer);
            if (compressedBatch.Length > 0) {
                CryptographicOperations.ZeroMemory(compressedBatch.GetBuffer().AsSpan(0, checked((int)compressedBatch.Length)));
                compressedBatch.SetLength(0);
            }
        }
    }

    #endregion

    #region Compression

    private static (ReadOnlyMemory<byte> Batch, byte[]? Buffer) DecompressBatch(ReadOnlyMemory<byte> payload) {
        byte marker = payload.Span[0];
        if (marker == unchecked((byte)PacketCompressionAlgorithm.None)) {
            return (payload[1..], null);
        }

        if (marker == (byte)PacketCompressionAlgorithm.Snappy) {
            ReadOnlySpan<byte> compressedSnappy = payload.Span[1..];
            int uncompressedLength = Snappy.GetUncompressedLength(compressedSnappy);
            byte[] output = ArrayPool<byte>.Shared.Rent(uncompressedLength);
            try {
                int written = Snappy.Decompress(compressedSnappy, output.AsSpan(0, uncompressedLength));
                return (output.AsMemory(0, written), output);
            } catch {
                ArrayPool<byte>.Shared.Return(output);
                throw;
            }
        }

        if (marker != (byte)PacketCompressionAlgorithm.ZLib) {
            throw new InvalidDataException($"Unsupported Bedrock compression marker 0x{marker:X2}.");
        }

        ReadOnlyMemory<byte> compressedData = payload[1..];
        byte[]? inputBuffer = null;
        if (!MemoryMarshal.TryGetArray(compressedData, out ArraySegment<byte> compressedSegment)) {
            inputBuffer = ArrayPool<byte>.Shared.Rent(compressedData.Length);
            compressedData.Span.CopyTo(inputBuffer);
            compressedSegment = new ArraySegment<byte>(inputBuffer, 0, compressedData.Length);
        }

        try {
            using MemoryStream compressed = new(compressedSegment.Array!, compressedSegment.Offset, compressedSegment.Count, false, true);
            using DeflateStream deflate = new(compressed, CompressionMode.Decompress);
            using MemoryStream batch = new();
            deflate.CopyTo(batch);

            int length = checked((int)batch.Length);
            byte[] output = ArrayPool<byte>.Shared.Rent(length);
            batch.GetBuffer().AsSpan(0, length).CopyTo(output);
            return (output.AsMemory(0, length), output);
        } finally {
            if (inputBuffer is not null) ArrayPool<byte>.Shared.Return(inputBuffer, clearArray: true);
        }
    }

    #endregion

}
