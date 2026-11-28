using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BasaltBE.Network.NetherNet;

internal static unsafe class Bindings {
    private const string Library = "perseus";

    [StructLayout(LayoutKind.Sequential)]
    internal struct Slice {
        internal byte* Ptr;
        internal nuint Length;
    }

    internal sealed class ServerHandle : SafeHandleZeroOrMinusOneIsInvalid {
        internal ServerHandle(nint value) : base(true) => SetHandle(value);

        protected override bool ReleaseHandle() {
            Destroy(handle);
            return true;
        }
    }

    [DllImport(Library, EntryPoint = "perseus_nethernet_create_with_identity", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status Create(ulong networkId, in Advertisement advertisement, in Options options,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? identityKeyPath, out nint handle);

    [DllImport(Library, EntryPoint = "perseus_nethernet_destroy", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern void Destroy(nint handle);

    [DllImport(Library, EntryPoint = "perseus_nethernet_set_data_callback", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status SetDataCallback(
        ServerHandle handle,
        delegate* unmanaged[Cdecl]<ulong, ulong, Channel, byte*, nuint, nint, void> callback,
        nint context);

    [DllImport(Library, EntryPoint = "perseus_nethernet_set_state_callback", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status SetStateCallback(
        ServerHandle handle,
        delegate* unmanaged[Cdecl]<ulong, ulong, PeerEvent, nint, void> callback,
        nint context);

    [DllImport(Library, EntryPoint = "perseus_nethernet_listen", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status Listen(ServerHandle handle);

    [DllImport(Library, EntryPoint = "perseus_nethernet_stop", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void Stop(ServerHandle handle);

    [DllImport(Library, EntryPoint = "perseus_nethernet_disconnect", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status Disconnect(ServerHandle handle, ulong remoteId, ulong connectionId);

    [DllImport(Library, EntryPoint = "perseus_nethernet_send", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status Send(ServerHandle handle, ulong remoteId, ulong connectionId, Channel channel, byte* data, nuint length);

    [DllImport(Library, EntryPoint = "perseus_nethernet_send_batch", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    internal static extern Status SendBatch(ServerHandle handle, ulong remoteId, ulong connectionId, Channel channel,
        Slice* slices, nuint count, out nuint sent);
}
