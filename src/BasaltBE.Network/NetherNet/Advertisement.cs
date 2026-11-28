using System.Runtime.InteropServices;

namespace BasaltBE.Network.NetherNet;

[StructLayout(LayoutKind.Sequential)]
internal struct Advertisement {
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string Name;
    internal int Protocol;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string Version;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string Level;
    internal int Players;
    internal int MaxPlayers;
    internal int GameType;
    internal byte EditorWorld;
    internal byte Hardcore;
    internal byte AcceptsOnlineAuth;
    internal byte AcceptsSelfSignedAuth;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string Nonce;
    internal int ConnectionType;
}
