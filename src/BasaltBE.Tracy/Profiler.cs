using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BasaltBE.Tracy.Bindings;

namespace BasaltBE.Basalt.Profiling;

public static class Profiler {
    public static bool Enabled;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ProfilerZone Zone(
        string zoneName,
        ProfilerTextHandler text,
        [CallerLineNumber] uint lineNumber = 0,
        [CallerFilePath] string? filePath = null,
        [CallerMemberName] string? memberName = null
    ) {
        if (!text.Enabled) return default;

        string message = text.GetText();
        ProfilerZone zone = Zone(zoneName, lineNumber: lineNumber, filePath: filePath, memberName: memberName);
        zone.SetText(message);
        return zone;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ProfilerZone Zone(
        string? zoneName = null,
        uint color = 0,
        [CallerLineNumber] uint lineNumber = 0,
        [CallerFilePath] string? filePath = null,
        [CallerMemberName] string? memberName = null
    ) {
        if (!Enabled) return default;

        nint address = GetSourceLocation(new(zoneName, filePath, memberName, lineNumber, color));
        return new ProfilerZone(TracyBindings.BeginZone(address, 1));
    }

    private static nint GetSourceLocation(SourceLocation sourceLocation) =>
        SourceCache.Locations.GetOrAdd(sourceLocation, static location => new Lazy<nint>(() => {
            TracyBindings.SourceLocation data = new() {
                Name = GetUtf8Pointer(location.Name),
                Function = GetUtf8Pointer(location.MemberName),
                File = GetUtf8Pointer(location.FilePath),
                Line = location.LineNumber,
                Color = location.Color
            };

            nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<TracyBindings.SourceLocation>());
            Marshal.StructureToPtr(data, pointer, false);
            return pointer;
        })).Value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FrameMark() {
        if (!Enabled) return;

        TracyBindings.FrameMark(0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetThreadName(string name) {
        if (!Enabled) return;

        TracyBindings.SetThreadName(GetUtf8Pointer(name));
    }

    private static nint GetUtf8Pointer(string? value) =>
        value is null ? 0 : SourceCache.Strings.GetOrAdd(value, static item =>
            new Lazy<nint>(() => Marshal.StringToCoTaskMemUTF8(item))).Value;

    private static class SourceCache {
        internal static readonly ConcurrentDictionary<string, Lazy<nint>> Strings = new(StringComparer.Ordinal);
        internal static readonly ConcurrentDictionary<SourceLocation, Lazy<nint>> Locations = new();
    }

    private readonly record struct SourceLocation(
        string? Name,
        string? FilePath,
        string? MemberName,
        uint LineNumber,
        uint Color
    );
}
