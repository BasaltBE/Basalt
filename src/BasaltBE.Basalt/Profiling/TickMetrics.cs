using System.Diagnostics;

namespace BasaltBE.Basalt.Profiling;

public sealed class TickMetrics {
    private const int Capacity = 100;
    private static readonly string[] PhaseNames = [
        "commands", "login completions", "inbound packets", "chunk loading", "simulation areas",
        "scheduled block updates", "entity and block simulation", "player ticks", "redstone",
        "chunk sends", "storage saves", "packet flush", "autosave"
    ];

    [ThreadStatic] private static TickMetrics? current;
    private TickMetrics? parent;
    private readonly long[] phases = new long[PhaseNames.Length];
    private readonly long[] samplePhases = new long[Capacity * PhaseNames.Length];

    private readonly Lock sync = new();
    private readonly long[] starts = new long[Capacity];
    private readonly long[] durations = new long[Capacity];
    private long total;
    private int count;
    private int next;

    public double LastMilliseconds {
        get {
            lock (sync)
                return count == 0 ? 0 : durations[(next + Capacity - 1) % Capacity] * 1000.0 / Stopwatch.Frequency;
        }
    }

    public double AverageMilliseconds {
        get {
            lock (sync)
                return count == 0 ? 0 : total * 1000.0 / Stopwatch.Frequency / count;
        }
    }

    public double Tps {
        get {
            lock (sync) {
                if (count < 2) return 0;

                long elapsed = starts[(next + Capacity - 1) % Capacity] - starts[count == Capacity ? next : 0];
                return elapsed > 0 ? (count - 1) * (double)Stopwatch.Frequency / elapsed : 0;
            }
        }
    }

    public double MaximumMilliseconds {
        get {
            lock (sync) {
                long maximum = 0;
                for (int index = 0; index < count; index++) maximum = Math.Max(maximum, durations[index]);
                return maximum * 1000.0 / Stopwatch.Frequency;
            }
        }
    }

    public (long Start, double Milliseconds, string Breakdown) DescribePeak() {
        lock (sync) {
            if (count == 0) return default;

            int peak = 0;
            for (int index = 1; index < count; index++) {
                if (durations[index] > durations[peak] ||
                    durations[index] == durations[peak] && starts[index] > starts[peak]) peak = index;
            }

            ReadOnlySpan<long> values = samplePhases.AsSpan(peak * PhaseNames.Length, PhaseNames.Length);
            Span<int> top = stackalloc int[3] { -1, -1, -1 };
            long measured = 0;
            for (int phase = 0; phase < values.Length; phase++) {
                long elapsed = values[phase];
                measured += elapsed;
                if (elapsed == 0) continue;
                for (int rank = 0; rank < top.Length; rank++) {
                    if (top[rank] >= 0 && elapsed <= values[top[rank]]) continue;
                    for (int shift = top.Length - 1; shift > rank; shift--) top[shift] = top[shift - 1];
                    top[rank] = phase;
                    break;
                }
            }

            List<string> parts = [];
            foreach (int phase in top) {
                if (phase < 0) break;
                parts.Add(FormattableString.Invariant($"{PhaseNames[phase]}: {ToMilliseconds(values[phase]):F3} ms"));
            }
            parts.Add(FormattableString.Invariant($"outside measured phases: {ToMilliseconds(Math.Max(0, durations[peak] - measured)):F3} ms"));
            return (starts[peak], ToMilliseconds(durations[peak]), string.Join(", ", parts));
        }
    }

    private static double ToMilliseconds(long value) => value * 1000.0 / Stopwatch.Frequency;

    internal TickScope Begin() {
        Array.Clear(phases);
        parent = current;
        current = this;
        return new TickScope(this);
    }

    internal static PhaseScope Measure(TickPhase phase) => current is { } metrics
        ? new PhaseScope(metrics, phase, Stopwatch.GetTimestamp())
        : default;

    internal readonly struct TickScope(TickMetrics metrics) : IDisposable {
        public void Dispose() {
            current = metrics.parent;
            metrics.parent = null;
        }
    }

    internal readonly struct PhaseScope(TickMetrics metrics, TickPhase phase, long start) : IDisposable {
        public void Dispose() {
            if (metrics is null) return;

            long elapsed = Stopwatch.GetTimestamp() - start;
            for (TickMetrics? target = metrics; target is not null; target = target.parent)
                target.phases[(int)phase] += elapsed;
        }
    }

    internal void Record(long start) {
        long duration = Stopwatch.GetTimestamp() - start;
        lock (sync) {
            total += duration - durations[next];
            phases.CopyTo(samplePhases, next * PhaseNames.Length);
            starts[next] = start;
            durations[next] = duration;
            count = Math.Min(count + 1, Capacity);
            if (++next == Capacity) next = 0;
        }
    }
}

internal enum TickPhase {
    Commands,
    Login,
    Inbound,
    ChunkLoading,
    SimulationAreas,
    ScheduledBlocks,
    Simulation,
    Players,
    Redstone,
    ChunkSends,
    StorageSaves,
    PacketFlush,
    Autosave
}
