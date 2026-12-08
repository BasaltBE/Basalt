using System.Runtime.CompilerServices;

namespace BasaltBE.Basalt.Profiling;

[InterpolatedStringHandler]
public ref struct ProfilerTextHandler {
    private DefaultInterpolatedStringHandler builder;

    internal readonly bool Enabled;

    public ProfilerTextHandler(int literalLength, int formattedCount, out bool enabled) {
        Enabled = enabled = Profiler.Enabled;
        builder = enabled ? new(literalLength, formattedCount) : default;
    }

    public void AppendLiteral(string value) => builder.AppendLiteral(value);
    public void AppendFormatted<T>(T value) => builder.AppendFormatted(value);
    public void AppendFormatted<T>(T value, string? format) => builder.AppendFormatted(value, format);
    public void AppendFormatted<T>(T value, int alignment) => builder.AppendFormatted(value, alignment);
    public void AppendFormatted<T>(T value, int alignment, string? format) => builder.AppendFormatted(value, alignment, format);
    public void AppendFormatted(ReadOnlySpan<char> value) => builder.AppendFormatted(value);
    public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string? format = null) =>
        builder.AppendFormatted(value, alignment, format);

    internal string GetText() => builder.ToStringAndClear();
}
