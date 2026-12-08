using System.Runtime.InteropServices;

namespace BasaltBE.Network.NetherNet;

[StructLayout(LayoutKind.Sequential)]
internal struct Options {
    internal byte Tls;
    internal byte EphemeralIdentity;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string? TlsCertificatePath;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string? TlsPrivateKeyPath;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string LanAddress;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string HttpAddress;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string RtcAddress;
    [MarshalAs(UnmanagedType.LPUTF8Str)] internal string? AdvertisedAddress;
    internal uint MaxPeers;
}
