using System.Net;

namespace BasaltBE.Network.Types;

internal readonly record struct TransportPeer(ulong NetworkId, ulong ConnectionId, IPAddress? Address = null);
