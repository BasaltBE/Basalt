using System.Runtime.InteropServices;

namespace BasaltBE.Tracy.Bindings;

internal static class TracyBindings {
    private const string Library = "TracyClient";

    [StructLayout(LayoutKind.Sequential)]
    internal struct SourceLocation {
        internal nint Name;
        internal nint Function;
        internal nint File;
        internal uint Line;
        internal uint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ZoneContext {
        internal uint Id;
        internal int Active;
    }

    [DllImport(Library, EntryPoint = "___tracy_emit_zone_begin", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern ZoneContext BeginZone(nint sourceLocation, int active);

    [DllImport(Library, EntryPoint = "___tracy_emit_zone_end", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void EndZone(ZoneContext context);

    [DllImport(Library, EntryPoint = "___tracy_emit_zone_text", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void ZoneText(ZoneContext context, [In] byte[] text, nuint length);

    [DllImport(Library, EntryPoint = "___tracy_emit_frame_mark", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void FrameMark(nint name);

    [DllImport(Library, EntryPoint = "___tracy_set_thread_name", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern void SetThreadName(nint name);
}
