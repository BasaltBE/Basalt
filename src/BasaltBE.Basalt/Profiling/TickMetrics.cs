using System.Diagnostics;
using BasaltBE.Basalt.Warmup;

namespace BasaltBE.Basalt.Profiling;

[Warmup]
public sealed class TickMetrics {
    private const int Capacity = 100;
    private static readonly string[] PhaseNames = [
        "commands", "login completions", "inbound packets", "chunk loading", "simulation areas",
        "scheduled block updates", "entity and block simulation", "player ticks", "redstone",
        "chunk sends", "storage saves", "packet flush", "autosave",
        "player roster", "autosave coordination", "profiler frame mark"
    ];

    [ThreadStatic] private static TickMetrics? current;
    private TickMetrics? parent;
    private readonly long[] phases = new long[PhaseNames.Length];
    private readonly long[] samplePhases = new long[Capacity * PhaseNames.Length];

    private readonly record struct PhaseGap(long Duration, TickPhase? Before, TickPhase? After);
    private readonly PhaseGap[] sampleGaps = new PhaseGap[Capacity];
    private PhaseGap largestGap;
    private long lastPhaseEnd;
    private TickPhase? lastPhase;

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
            List<(int Phase, long Elapsed)> ranked = [];
            long measured = 0;
            for (int phase = 0; phase < values.Length; phase++) {
                long elapsed = values[phase];
                measured += elapsed;
                if (elapsed != 0) ranked.Add((phase, elapsed));
            }

            ranked.Sort(static (left, right) => right.Elapsed.CompareTo(left.Elapsed));
            List<string> parts = [];
            foreach ((int phase, long elapsed) in ranked) {
                if (ToMilliseconds(elapsed) <= 1) continue;
                parts.Add(FormattableString.Invariant($"{PhaseNames[phase]}: {ToMilliseconds(elapsed):F3} ms"));
            }

            double remaining = ToMilliseconds(Math.Max(0, durations[peak] - measured));
            if (remaining > 1) parts.Add(FormattableString.Invariant($"unattributed elapsed time: {remaining:F3} ms"));
            PhaseGap gap = sampleGaps[peak];
            double gapMilliseconds = ToMilliseconds(gap.Duration);
            if (gapMilliseconds > 1) {
                string before = gap.Before is { } previous ? PhaseNames[(int)previous] : "tick start";
                string after = gap.After is { } nextPhase ? PhaseNames[(int)nextPhase] : "tick end";
                parts.Add(FormattableString.Invariant($"largest gap from {before} to {after}: {gapMilliseconds:F3} ms"));
            }
            return (starts[peak], ToMilliseconds(durations[peak]), string.Join(", ", parts));
        }
    }

    private static double ToMilliseconds(long value) => value * 1000.0 / Stopwatch.Frequency;

    internal TickScope Begin(long start) {
        Array.Clear(phases);
        largestGap = default;
        lastPhaseEnd = start;
        lastPhase = null;
        parent = current;
        current = this;
        return new TickScope(this);
    }

    internal static PhaseScope Measure(TickPhase phase) {
        if (current is not { } metrics) return default;

        long start = Stopwatch.GetTimestamp();
        for (TickMetrics? target = metrics; target is not null; target = target.parent)
            target.RecordGap(start, phase);
        return new PhaseScope(metrics, phase, start);
    }

    private void RecordGap(long end, TickPhase? nextPhase) {
        long duration = end - lastPhaseEnd;
        if (duration > largestGap.Duration) largestGap = new(duration, lastPhase, nextPhase);
    }

    [Warmup]
    internal readonly struct TickScope(TickMetrics metrics) : IDisposable {
        public void Dispose() {
            current = metrics.parent;
            metrics.parent = null;
        }
    }

    [Warmup]
    internal readonly struct PhaseScope(TickMetrics metrics, TickPhase phase, long start) : IDisposable {
        public void Dispose() {
            if (metrics is null) return;

            long end = Stopwatch.GetTimestamp();
            for (TickMetrics? target = metrics; target is not null; target = target.parent) {
                target.phases[(int)phase] += end - start;
                target.lastPhaseEnd = end;
                target.lastPhase = phase;
            }
        }
    }

    internal void Record(long start) {
        long end = Stopwatch.GetTimestamp();
        long duration = end - start;
        RecordGap(end, null);
        lock (sync) {
            total += duration - durations[next];
            phases.CopyTo(samplePhases, next * PhaseNames.Length);
            sampleGaps[next] = largestGap;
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
    Autosave,
    PlayerRoster,
    AutosaveCoordination,
    ProfilerFrameMark
}
