namespace BasaltBE.Network.Types;

public sealed class PeerDisconnectedException(NetworkPeer peer) : InvalidOperationException("Peer is not connected.") {
    public readonly NetworkPeer Peer = peer;
}
