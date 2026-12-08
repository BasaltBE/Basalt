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

    private const int ThreadCacheMask = 255;

    [ThreadStatic]
    private static CachedLocation[]? threadCache;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ProfilerZone Zone(
        string? zoneName = null,
        uint color = 0,
        [CallerLineNumber] uint lineNumber = 0,
        [CallerFilePath] string? filePath = null,
        [CallerMemberName] string? memberName = null
    ) {
        if (!Enabled) return default;

        nint address = GetSourceLocation(zoneName, filePath, memberName, lineNumber, color);
        return new ProfilerZone(TracyBindings.BeginZone(address, 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint GetSourceLocation(
        string? zoneName,
        string? filePath,
        string? memberName,
        uint lineNumber,
        uint color
    ) {
        CachedLocation[] cache = threadCache ??= new CachedLocation[ThreadCacheMask + 1];
        int slotIndex = (unchecked((int)lineNumber * 31) ^
            RuntimeHelpers.GetHashCode(filePath) ^
            RuntimeHelpers.GetHashCode(zoneName)) & ThreadCacheMask;
        ref CachedLocation slot = ref cache[slotIndex];
        if (slot.Address != 0 &&
            slot.LineNumber == lineNumber &&
            slot.Color == color &&
            ReferenceEquals(slot.Name, zoneName) &&
            ReferenceEquals(slot.FilePath, filePath) &&
            ReferenceEquals(slot.MemberName, memberName)) {
            return slot.Address;
        }

        return GetSourceLocationSlow(ref slot, zoneName, filePath, memberName, lineNumber, color);
    }

    private static nint GetSourceLocationSlow(
        ref CachedLocation slot,
        string? zoneName,
        string? filePath,
        string? memberName,
        uint lineNumber,
        uint color
    ) {
        SourceLocation key = new(zoneName, filePath, memberName, lineNumber, color);
        if (!SourceCache.Locations.TryGetValue(key, out nint address)) {
            lock (SourceCache.Sync) {
                if (!SourceCache.Locations.TryGetValue(key, out address)) {
                    TracyBindings.SourceLocation data = new() {
                        Name = GetUtf8Pointer(key.Name),
                        Function = GetUtf8Pointer(key.MemberName),
                        File = GetUtf8Pointer(key.FilePath),
                        Line = key.LineNumber,
                        Color = key.Color
                    };

                    address = Marshal.AllocHGlobal(Marshal.SizeOf<TracyBindings.SourceLocation>());
                    Marshal.StructureToPtr(data, address, false);
                    SourceCache.Locations.TryAdd(key, address);
                }
            }
        }

        slot = new CachedLocation {
            Name = zoneName,
            FilePath = filePath,
            MemberName = memberName,
            LineNumber = lineNumber,
            Color = color,
            Address = address
        };
        return address;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void FrameMark() {
        if (!Enabled) return;

        TracyBindings.FrameMark(0);
    }

    private static int prelinked;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetThreadName(string name) {
        if (!Enabled) return;

        if (Interlocked.Exchange(ref prelinked, 1) == 0) {
            Marshal.PrelinkAll(typeof(TracyBindings));
        }

        TracyBindings.SetThreadName(GetUtf8Pointer(name));
    }

    private static nint GetUtf8Pointer(string? value) {
        if (value is null) return 0;
        if (SourceCache.Strings.TryGetValue(value, out nint pointer)) return pointer;
        lock (SourceCache.Sync) {
            if (!SourceCache.Strings.TryGetValue(value, out pointer)) {
                pointer = Marshal.StringToCoTaskMemUTF8(value);
                SourceCache.Strings.TryAdd(value, pointer);
            }
        }
        return pointer;
    }

    private static class SourceCache {
        internal static readonly Lock Sync = new();
        internal static readonly ConcurrentDictionary<string, nint> Strings = new(StringComparer.Ordinal);
        internal static readonly ConcurrentDictionary<SourceLocation, nint> Locations = new();
    }

    private struct CachedLocation {
        public string? Name;
        public string? FilePath;
        public string? MemberName;
        public uint LineNumber;
        public uint Color;
        public nint Address;
    }

    private readonly record struct SourceLocation(
        string? Name,
        string? FilePath,
        string? MemberName,
        uint LineNumber,
        uint Color
    );
}
