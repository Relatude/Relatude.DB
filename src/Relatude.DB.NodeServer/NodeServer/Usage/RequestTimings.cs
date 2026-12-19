using System.Diagnostics;

namespace Relatude.DB.NodeServer.Usage;

/// <summary>
/// How long requests took between two takes: the count, total, longest, those over a second, and a histogram of
/// buckets 15% apart from 0.1 ms to about 90 s, which the median and the 95th percentile are read from (within 7%),
/// so no request is kept. One instance per period, swapped out whole at a take; a request ending as it is swapped
/// may land in the old one and be lost, which a count of this kind can bear.
/// </summary>
sealed class RequestTimings {
    const int _buckets = 100;
    const double _first = 0.1, _ratio = 1.15;
    static readonly double _logRatio = Math.Log(_ratio);
    static readonly double _ticksPerMs = Stopwatch.Frequency / 1000.0;

    readonly long[] _counts = new long[_buckets];
    long _count, _totalTicks, _maxTicks, _slow;

    public void Add(long ticks) {
        if (ticks < 0) ticks = 0;
        Interlocked.Increment(ref _count);
        Interlocked.Add(ref _totalTicks, ticks);
        var max = Volatile.Read(ref _maxTicks);
        while (ticks > max) {
            var was = Interlocked.CompareExchange(ref _maxTicks, ticks, max);
            if (was == max) break;
            max = was;
        }
        var ms = ticks / _ticksPerMs;
        if (ms >= 1000) Interlocked.Increment(ref _slow);
        Interlocked.Increment(ref _counts[BucketOf(ms)]);
    }

    internal static int BucketOf(double ms) =>
        ms < _first ? 0 : Math.Min(_buckets - 1, 1 + (int)Math.Floor(Math.Log(ms / _first) / _logRatio));

    // the middle of a bucket on a log scale
    internal static double MiddleOf(int bucket) => bucket == 0 ? _first / 2 : _first * Math.Pow(_ratio, bucket - 1) * Math.Sqrt(_ratio);

    public long Count => Volatile.Read(ref _count);
    public long Slow => Volatile.Read(ref _slow);
    public double TotalMs => Volatile.Read(ref _totalTicks) / _ticksPerMs;
    public double MaxMs => Volatile.Read(ref _maxTicks) / _ticksPerMs;

    /// <summary>The time a share of the requests took no longer than, 0.5 the median; 0 with none.</summary>
    public double Percentile(double share) {
        long total = 0;
        for (var i = 0; i < _buckets; i++) total += Volatile.Read(ref _counts[i]);
        if (total == 0) return 0;
        var rank = Math.Max(1, (long)Math.Ceiling(share * total));
        long seen = 0;
        for (var i = 0; i < _buckets; i++) {
            seen += Volatile.Read(ref _counts[i]);
            if (seen >= rank) return Math.Min(MiddleOf(i), MaxMs);
        }
        return MaxMs;
    }
}
