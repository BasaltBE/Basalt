using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Network.Login;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Logging;
using BasaltBE.Nbt.Types;
using BasaltBE.Network.Types;
using BasaltBE.Protocol;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class LoginHandler(NetworkManager network) {
    private const int MaximumConcurrentAuthentications = 4;
    private readonly NetworkManager network = network;
    private readonly LoginAuthenticator authenticator = new();
    private readonly ConcurrentDictionary<NetworkPeer, byte> pending = [];
    private readonly ConcurrentQueue<LoginCompletion> completed = new();
    private int activeAuthentications;
    private int disposed;

    private readonly record struct LoginCompletion(
        NetworkPeer Peer,
        AuthenticatedLogin? Login,
        CompoundTag? PlayerData,
        long PlayerDataVersion,
        bool PlayerDataLoaded,
        Exception? Error
    );

    private sealed record AuthenticationRequest(LoginHandler Handler, NetworkPeer Peer, byte[] ConnectionRequest);

    internal void Start() => authenticator.Start();

    public void Handle(NetworkPeer peer, Player? player, LoginPacket packet) {
        using ProfilerZone zone = Profiler.Zone("Network.Login");
        if (player is not null || !network.CompressionNegotiated(peer))
            throw new InvalidDataException("Bedrock Login arrived outside the expected connection state.");

        if (packet.ClientNetworkVersion < BedrockProtocol.MinimumProtocolVersion ||
            packet.ClientNetworkVersion > BedrockProtocol.ProtocolVersion) {
            network.RejectProtocol(peer, packet.ClientNetworkVersion);
            return;
        }

        QueueLoginAuthentication(peer, packet.ConnectionRequest);
    }

    private void QueueLoginAuthentication(NetworkPeer peer, ReadOnlyMemory<byte> connectionRequest) {
        if (Volatile.Read(ref disposed) != 0) return;
        if (Interlocked.Increment(ref activeAuthentications) > MaximumConcurrentAuthentications) {
            Interlocked.Decrement(ref activeAuthentications);
            network.Disconnect(peer);
            return;
        }
        if (!pending.TryAdd(peer, 0)) {
            Interlocked.Decrement(ref activeAuthentications);
            network.Disconnect(peer);
            return;
        }

        byte[] request = connectionRequest.ToArray();
        AuthenticationRequest work = new(this, peer, request);
        if (ThreadPool.QueueUserWorkItem(static request => {
            LoginHandler handler = request.Handler;
            AuthenticatedLogin? login = null;
            CompoundTag? playerData = null;
            long playerDataVersion = 0;
            bool playerDataLoaded = false;
            Exception? error = null;
            try {
                login = handler.authenticator.Authenticate(request.ConnectionRequest);
                if (Volatile.Read(ref handler.disposed) == 0) {
                    playerData = handler.network.Server.PlayerData.Load(login.Value.Xuid, out playerDataVersion);
                    playerDataLoaded = true;
                }
            } catch (Exception authenticationError) {
                error = authenticationError;
            } finally {
                CryptographicOperations.ZeroMemory(request.ConnectionRequest);
                Interlocked.Decrement(ref handler.activeAuthentications);
            }

            if (Volatile.Read(ref handler.disposed) != 0) {
                if (login is { } authenticated) CryptographicOperations.ZeroMemory(authenticated.Skin);
                return;
            }

            handler.completed.Enqueue(new LoginCompletion(
                request.Peer, login, playerData, playerDataVersion, playerDataLoaded, error));
        }, work, preferLocal: false))
            return;

        pending.TryRemove(peer, out _);
        Interlocked.Decrement(ref activeAuthentications);
        CryptographicOperations.ZeroMemory(request);
        throw new InvalidOperationException("Could not queue Bedrock login authentication.");
    }

    internal bool HasCompletions => !completed.IsEmpty;

    internal void ProcessCompletions(World world) {
        if (completed.IsEmpty || !ReferenceEquals(world, network.Server.GetWorld())) return;

        using ProfilerZone profile = Profiler.Zone("Login.ProcessCompletions");

        for (int processed = 0;
             processed < MaximumConcurrentAuthentications && completed.TryDequeue(out LoginCompletion completion);
             processed++) {
            if (!pending.TryRemove(completion.Peer, out _) || !network.PeerConnected(completion.Peer)) {
                if (completion.Login is { } abandoned) CryptographicOperations.ZeroMemory(abandoned.Skin);
                continue;
            }

            if (completion.Error is not null) {
                Logger.Scoped("Network").Warn(
                    $"Login failed: {completion.Error.Message}"
                );
                network.Disconnect(completion.Peer);
                continue;
            }

            try {
                Complete(completion.Peer, completion.Login!.Value, completion.PlayerData, completion.PlayerDataVersion, completion.PlayerDataLoaded);
            } catch (Exception error) when (
                error is InvalidDataException or InvalidOperationException or ArgumentException or ObjectDisposedException) {
                Logger.Scoped("Network").Warn(
                    $"Login failed: {error.Message}"
                );
                network.Disconnect(completion.Peer);
            }
        }
    }

    internal void Disconnected(NetworkPeer peer) => pending.TryRemove(peer, out _);

    private void Complete(
        NetworkPeer peer,
        AuthenticatedLogin login,
        CompoundTag? preloadedData,
        long preloadedVersion,
        bool hasPreloadedData
    ) {
        long started = Stopwatch.GetTimestamp();
        CompoundTag? playerData = hasPreloadedData &&
            network.Server.PlayerData.GetSaveVersion(login.Xuid) == preloadedVersion
            ? preloadedData
            : network.Server.PlayerData.Load(login.Xuid);
        long dataLoaded = Stopwatch.GetTimestamp();
        World world = network.Server.GetWorld();
        Dimension dimension = world.GetDimension(DimensionType.Overworld)
            ?? throw new InvalidOperationException("The default world has no overworld dimension.");
        bool restoredLocation = false;
        if (playerData?.Get<StringTag>("World") is { } savedWorld &&
            playerData.Get<StringTag>("Dimension") is { } savedDimension) {
            foreach (World candidate in network.Server.Worlds) {
                if (!string.Equals(candidate.Identifier, savedWorld.Value, StringComparison.OrdinalIgnoreCase) ||
                    candidate.GetDimension(savedDimension.Value) is not { } restoredDimension)
                    continue;

                world = candidate;
                dimension = restoredDimension;
                restoredLocation = true;
                break;
            }
        }
        long beforePlayer = Stopwatch.GetTimestamp();
        Player player = new(
            network,
            world,
            dimension,
            peer,
            login.Username,
            login.Xuid,
            login.Uuid,
            login.DeviceOS,
            login.DeviceName,
            login.Skin
        );
        long beforeRestore = Stopwatch.GetTimestamp();
        if (playerData is not null) player.LoadData(playerData, restoredLocation);
        long playerReady = Stopwatch.GetTimestamp();

        try {
            network.AddPlayer(player);
            long registered = Stopwatch.GetTimestamp();
            player.SendPacket(new PlayStatusPacket { Status = PlayStatus.LoginSuccess });
            long loginSent = Stopwatch.GetTimestamp();
            PlayerJoinEvent joined = new(player);
            if (network.Server.Events.HasSubscribers<PlayerJoinEvent>()) network.Server.Events.Emit(joined);
            if (!joined.IsCanceled() && joined.Message is { Length: > 0 } message && !player.Disposed) {
                network.Server.Broadcast(new TextPacket {
                    Type = TextMessageType.Raw,
                    Message = message
                });
            }

            long completed = Stopwatch.GetTimestamp();
            Logger.Scoped("Network").Info($"Player {player.Username} Logged in.");
            if (Stopwatch.GetElapsedTime(started, completed).TotalMilliseconds >= 50) {
                double load = Stopwatch.GetElapsedTime(started, dataLoaded).TotalMilliseconds;
                double location = Stopwatch.GetElapsedTime(dataLoaded, beforePlayer).TotalMilliseconds;
                double setup = Stopwatch.GetElapsedTime(beforePlayer, beforeRestore).TotalMilliseconds;
                double restore = Stopwatch.GetElapsedTime(beforeRestore, playerReady).TotalMilliseconds;
                double admission = Stopwatch.GetElapsedTime(playerReady, registered).TotalMilliseconds;
                double response = Stopwatch.GetElapsedTime(registered, loginSent).TotalMilliseconds;
                double join = Stopwatch.GetElapsedTime(loginSent, completed).TotalMilliseconds;
                Logger.Scoped("Network").Warn(FormattableString.Invariant(
                    $"Slow login for {player.Username} (player data: {load:F3} ms, location lookup: {location:F3} ms, player construction: {setup:F3} ms, state restore: {restore:F3} ms, admission: {admission:F3} ms, login reply: {response:F3} ms, join event: {join:F3} ms)."
                ));
            }
        } catch {
            network.RemovePlayer(peer);
            player.Dispose();
            throw;
        }
    }

    internal void Dispose() {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        authenticator.Dispose();
        pending.Clear();
        completed.Clear();
    }
}
