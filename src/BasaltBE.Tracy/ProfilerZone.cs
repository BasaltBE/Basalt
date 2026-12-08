using System.Text;
using BasaltBE.Tracy.Bindings;

namespace BasaltBE.Basalt.Profiling;

public readonly struct ProfilerZone : IDisposable {
    private readonly TracyBindings.ZoneContext context;

    internal ProfilerZone(TracyBindings.ZoneContext context) {
        this.context = context;
    }

    internal void SetText(string text) {
        if (context.Active == 0 || text.Length == 0 || Encoding.UTF8.GetByteCount(text) >= ushort.MaxValue) return;

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        TracyBindings.ZoneText(context, bytes, (nuint)bytes.Length);
    }

    public void Dispose() {
        if (context.Active != 0) TracyBindings.EndZone(context);
    }
}
