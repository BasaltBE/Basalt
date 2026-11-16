namespace BasaltBE.Network.Types;

public readonly record struct NetworkPeer {
    internal NetworkPeer(ulong value) => Value = value;

    internal ulong Value { get; }
}
