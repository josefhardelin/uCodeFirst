using System.Diagnostics;
using System.Text;

namespace uCodeFirst.Sync;

// Opt-in fine-grained timing for the startup sync/dry run (uCodeFirst:DetailedTimings). Ambient via AsyncLocal
// rather than injected, so the engines (and the tests that construct them directly) need no extra dependency:
// call sites wrap work in `using (SyncProfiler.Measure("contentType.save", alias))`, which is a no-op unless a
// session was started further up the async call chain.
//
// Measurements nest (a pass contains its gets and saves), so totals across operations overlap — compare an
// operation with its siblings, not with the grand total.
internal static class SyncProfiler
{
    private static readonly AsyncLocal<Session?> Current = new();

    public static Session Start()
    {
        var session = new Session();
        Current.Value = session;
        return session;
    }

    public static Scope Measure(string operation, string? item = null) =>
        Current.Value is { } session ? new Scope(session, operation, item, Stopwatch.GetTimestamp()) : default;

    public static async Task<T> MeasureAsync<T>(string operation, string? item, Func<Task<T>> action)
    {
        using var _ = Measure(operation, item);
        return await action();
    }

    public static T Measure<T>(string operation, string? item, Func<T> action)
    {
        using var _ = Measure(operation, item);
        return action();
    }

    public readonly struct Scope : IDisposable
    {
        private readonly Session? _session;
        private readonly string _operation;
        private readonly string? _item;
        private readonly long _start;

        internal Scope(Session session, string operation, string? item, long start)
        {
            _session = session;
            _operation = operation;
            _item = item;
            _start = start;
        }

        public void Dispose() =>
            _session?.Record(_operation, _item, Stopwatch.GetElapsedTime(_start).TotalMilliseconds);
    }

    internal sealed class Session : IDisposable
    {
        private const int SlowestCount = 25;

        private readonly long _start = Stopwatch.GetTimestamp();
        private readonly object _lock = new();
        private readonly Dictionary<string, Stats> _byOperation = new();
        private readonly List<(string Operation, string? Item, double Ms)> _all = [];

        internal void Record(string operation, string? item, double ms)
        {
            lock (_lock)
            {
                if (!_byOperation.TryGetValue(operation, out var stats))
                    _byOperation[operation] = stats = new Stats();

                stats.Count++;
                stats.TotalMs += ms;
                if (ms > stats.MaxMs)
                {
                    stats.MaxMs = ms;
                    stats.MaxItem = item;
                }

                _all.Add((operation, item, ms));
            }
        }

        public string Report()
        {
            lock (_lock)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"uCodeFirst detailed timings (total {Stopwatch.GetElapsedTime(_start).TotalMilliseconds:F1} ms; nested operations overlap):");
                sb.AppendLine($"  {"operation",-36} {"count",7} {"total ms",10} {"avg ms",9} {"max ms",9}  slowest");

                foreach (var (operation, stats) in _byOperation.OrderByDescending(kv => kv.Value.TotalMs))
                {
                    sb.AppendLine(
                        $"  {operation,-36} {stats.Count,7} {stats.TotalMs,10:F1} {stats.TotalMs / stats.Count,9:F2} {stats.MaxMs,9:F1}  {stats.MaxItem}");
                }

                sb.AppendLine($"Slowest {SlowestCount} individual operations:");
                foreach (var (operation, item, ms) in _all.OrderByDescending(m => m.Ms).Take(SlowestCount))
                    sb.AppendLine($"  {ms,9:F1} ms  {operation}{(item is null ? "" : $" '{item}'")}");

                return sb.ToString().TrimEnd();
            }
        }

        public void Dispose() => Current.Value = null;

        private sealed class Stats
        {
            public int Count;
            public double TotalMs;
            public double MaxMs;
            public string? MaxItem;
        }
    }
}
