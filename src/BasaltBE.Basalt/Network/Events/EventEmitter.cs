using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Basalt.Binary;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;
using BinaryReader = Basalt.Binary.BinaryReader;

namespace BasaltBE.Basalt.Network.Events;

public sealed class EventEmitter {
    private const int FastTableCapacity = 1024;

    private readonly Lock registerSync = new();
    private IPacketDispatcher?[] fastDispatchers = new IPacketDispatcher?[512];
    private readonly ConcurrentDictionary<uint, IPacketDispatcher> overflowDispatchers = [];

    public void Subscribe<TPacket>(
        PacketEvent<TPacket> packetEvent,
        Action<NetworkPeer, Player?, TPacket> subscriber
    ) where TPacket : DataPacket, new() {
        ArgumentNullException.ThrowIfNull(packetEvent);
        ArgumentNullException.ThrowIfNull(subscriber);
        IPacketDispatcher dispatcher = GetOrAddDispatcher<TPacket>(packetEvent.PacketId);
        if (dispatcher is not PacketDispatcher<TPacket> typedDispatcher)
            throw new InvalidOperationException($"Packet ID 0x{packetEvent.PacketId:X} is already registered for another packet type.");
        typedDispatcher.Subscribe(subscriber);
    }

    internal bool Emit(uint packetId, NetworkPeer peer, Player? player, ReadOnlyMemory<byte> payload) {
        using ProfilerZone zone = Profiler.Zone("Network.Dispatch");
        IPacketDispatcher? dispatcher = FindDispatcher(packetId);
        if (dispatcher is null) return false;
        dispatcher.Emit(packetId, peer, player, payload);
        return true;
    }

    [Warmup(Invoke = true)]
    private static void WarmupHandlers(Server server) {
        foreach (IPacketDispatcher? dispatcher in Volatile.Read(ref server.Network.Events.fastDispatchers)) {
            dispatcher?.Warmup();
        }
        foreach (IPacketDispatcher dispatcher in server.Network.Events.overflowDispatchers.Values) {
            dispatcher.Warmup();
        }
    }

    internal string PacketName(uint id) => FindDispatcher(id) is { } dispatcher
        ? dispatcher.PacketType.Name
        : "Unknown";

    private IPacketDispatcher? FindDispatcher(uint packetId) {
        IPacketDispatcher?[] table = Volatile.Read(ref fastDispatchers);
        if (packetId < (uint)table.Length)
            return table[packetId];
        return overflowDispatchers.TryGetValue(packetId, out IPacketDispatcher? dispatcher) ? dispatcher : null;
    }

    private IPacketDispatcher GetOrAddDispatcher<TPacket>(uint packetId) where TPacket : DataPacket, new() {
        if (packetId >= FastTableCapacity)
            return overflowDispatchers.GetOrAdd(packetId, static _ => new PacketDispatcher<TPacket>());

        lock (registerSync) {
            if (packetId >= (uint)fastDispatchers.Length) {
                int newSize = fastDispatchers.Length;
                while (newSize <= packetId) newSize = Math.Min(FastTableCapacity, newSize * 2);
                IPacketDispatcher?[] resized = new IPacketDispatcher?[newSize];
                fastDispatchers.CopyTo(resized, 0);
                Volatile.Write(ref fastDispatchers, resized);
            }

            return fastDispatchers[packetId] ??= new PacketDispatcher<TPacket>();
        }
    }

    private interface IPacketDispatcher {
        Type PacketType { get; }
        void Emit(uint packetId, NetworkPeer peer, Player? player, ReadOnlyMemory<byte> payload);
        void Warmup();
    }

    private sealed class PacketDispatcher<TPacket> : IPacketDispatcher where TPacket : DataPacket, new() {
        public Type PacketType => typeof(TPacket);
        private readonly Lock sync = new();
        private Action<NetworkPeer, Player?, TPacket>[] subscribers = [];

        public void Subscribe(Action<NetworkPeer, Player?, TPacket> subscriber) {
            lock (sync)
                Volatile.Write(ref subscribers, [.. subscribers, subscriber]);
        }

        public void Warmup() {
            if (typeof(PacketDispatcher<TPacket>).GetMethod(nameof(Emit)) is { } emit) {
                WarmupLoader.PrepareMethod(emit, typeof(TPacket).TypeHandle);
            }
            foreach (Action<NetworkPeer, Player?, TPacket> subscriber in Volatile.Read(ref subscribers)) {
                WarmupLoader.PrepareDelegate(subscriber);
            }
        }

        public void Emit(uint packetId, NetworkPeer peer, Player? player, ReadOnlyMemory<byte> payload) {
            long started = Stopwatch.GetTimestamp();
            TPacket packet = new();
            int offset = 0;
            try {
                using (Profiler.Zone("Network.DeserializePacket")) {
                    BinaryReader reader = new(payload.Span, ref offset);
                    packet.Deserialize(ref reader);
                    if (offset != payload.Length) {
                        int remaining = payload.Length - offset;
                        int length = Math.Min(remaining, 32);
                        string tail = Convert.ToHexString(payload.Span.Slice(offset, length));
                        string truncated = remaining > length ? " (truncated)" : string.Empty;
                        throw new InvalidDataException(
                            $"Bedrock packet 0x{packetId:X} has trailing data at offset {offset}: " +
                            $"{remaining} bytes remain, tail: {tail}{truncated}."
                        );
                    }
                }
            } catch (Exception error) when (
                packetId == PacketEvents.ItemStackRequest.PacketId &&
                error is IndexOutOfRangeException or InvalidDataException or ArgumentOutOfRangeException or OverflowException or FormatException) {
                int length = Math.Min(payload.Length, 256);
                string prefix = Convert.ToHexString(payload.Span[..length]);
                string truncated = payload.Length > length ? " (truncated)" : string.Empty;
                Logger.Scoped("Network").Warn(
                    $"Could not decode item stack request: {error.Message} " +
                    $"({payload.Length} bytes, payload: {prefix}{truncated})."
                );
                return;
            }

            long decoded = Stopwatch.GetTimestamp();
            try {
                using (Profiler.Zone("Network.HandlePacket")) {
                    foreach (Action<NetworkPeer, Player?, TPacket> subscriber in Volatile.Read(ref subscribers))
                        subscriber(peer, player, packet);
                }
            } finally {
                if (packet is LoginPacket login && MemoryMarshal.TryGetArray(login.ConnectionRequest, out ArraySegment<byte> request))
                    CryptographicOperations.ZeroMemory(request.AsSpan());

                long completed = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(started, completed).TotalMilliseconds >= 50) {
                    double decode = Stopwatch.GetElapsedTime(started, decoded).TotalMilliseconds;
                    double handle = Stopwatch.GetElapsedTime(decoded, completed).TotalMilliseconds;
                    Logger.Scoped("Network").Debug(FormattableString.Invariant(
                        $"Slow inbound packet {typeof(TPacket).Name} (ID: 0x{packetId:X}, decode: {decode:F3} ms, handling: {handle:F3} ms)."
                    ));
                }
            }
        }
    }
}
