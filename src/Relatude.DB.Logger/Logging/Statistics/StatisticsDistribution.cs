using System.Globalization;

namespace Relatude.DB.Logging.Statistics;

/// <summary>
/// The buckets numbers are counted in: 64 to every doubling, so a bucket is at most 1/64 as wide as its values are
/// large, and its middle at most 1/128 (0.8%) from any of them. The bucket's key is the top of the number's own bits,
/// so finding it is a shift, and keys sort as the numbers do. Whole numbers below <see cref="Exact"/> have a bucket each.
/// </summary>
static class ValueBuckets {
    public const int Exact = 128;
    const int mantissaBits = 6;
    const int shift = 52 - mantissaBits;
    public static int KeyOf(double value) {
        var key = (int)(BitConverter.DoubleToInt64Bits(Math.Abs(value)) >> shift);
        return value < 0 ? -key : key;
    }
    // the edge of the bucket nearest zero, and the one furthest from it
    static double inner(int key) => BitConverter.Int64BitsToDouble((long)Math.Abs(key) << shift);
    static double outer(int key) => Math.Min(double.MaxValue, BitConverter.Int64BitsToDouble((long)(Math.Abs(key) + 1) << shift));
    public static double From(int key) => key < 0 ? -outer(key) : inner(key);
    public static double To(int key) => key < 0 ? -inner(key) : key == 0 ? 0 : outer(key);
    /// <summary>The value a bucket stands for; <paramref name="whole"/> is the middle of the whole numbers in it.</summary>
    public static double Middle(int key, bool whole) {
        if (key == 0) return 0;
        double a = inner(key), b = outer(key);
        if (whole) (a, b) = (Math.Ceiling(a), Math.Ceiling(b) - 1);
        var middle = a + (b - a) / 2;
        return key < 0 ? -middle : middle;
    }
    /// <summary>The share of a bucket that is below an edge, its numbers taken as evenly spread.</summary>
    public static double ShareBelow(int key, double edge, bool whole) {
        if (key == 0) return edge > 0 ? 1 : 0;
        double from = From(key), to = To(key);
        if (whole) {
            double a = Math.Ceiling(inner(key)), b = Math.Ceiling(outer(key)) - 1;
            from = key < 0 ? -b : a;
            to = from + (b - a) + 1; // past the last of them
            edge = Math.Ceiling(edge);
        }
        return Math.Clamp((edge - from) / (to - from), 0, 1);
    }
    public static double WidthAt(double value) => outer(KeyOf(value)) - inner(KeyOf(value));
}

/// <summary>A number and the bucket it belongs in, found once for all the intervals it is counted in.</summary>
public readonly record struct BucketedValue(double Value, int Key);

/// <summary>
/// How the numbers of a column were spread, per interval: what <see cref="StatisticsType.Median"/> and
/// <see cref="StatisticsType.Histogram"/> are both read from. No number is kept, only how many fell in each bucket
/// (<see cref="ValueBuckets"/>), and those add up, so any range of intervals is as exact as one.
/// </summary>
public sealed class StatisticsDistribution : StatisticsBase<AggregatorDistribution, BucketedValue> {
    public StatisticsDistribution(StatisticsInfo info, DayOfWeek firstDayOfWeek, string key, bool wholeNumbers) : base(info, firstDayOfWeek, key) => WholeNumbers = wholeNumbers;
    public bool WholeNumbers { get; }
    public override void RecordIfPossible(DateTime dtUtc, object value) {
        double number;
        if (value is double d) number = d;
        else if (value is int i) number = i;
        else if (value is float f) number = f;
        else if (value is long l) number = l;
        else if (value is uint ui) number = ui;
        else if (value is ulong ul) number = ul;
        else if (value is not string s || !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return;
        if (double.IsFinite(number)) Record(dtUtc, new BucketedValue(number, ValueBuckets.KeyOf(number)));
    }
    protected override StatisticsIntervalBase<AggregatorDistribution, BucketedValue> CreateStatistics(StatisticsInfo info, IntervalType intervalType, int maxNoIntervals, DayOfWeek firstDayOfWeek) {
        return new DistributionIntervals(info, intervalType, maxNoIntervals, firstDayOfWeek);
    }
    public override bool CanCombine => true;
    public override Interval<AggregatorDistribution> Combine(List<Interval<AggregatorDistribution>> values, DateTime from, DateTime to, IntervalType interval) {
        var combined = new AggregatorDistribution(); // a new one: the intervals' own go on being counted into
        foreach (var v in values) if (v.HasValue) combined.Add(v.Value);
        return combined.Count == 0 ? new(from, to) : new(from, to, combined);
    }
}
sealed class DistributionIntervals : StatisticsIntervalBase<AggregatorDistribution, BucketedValue> {
    public DistributionIntervals(StatisticsInfo info, IntervalType intervalType, int maxNoIntervals, DayOfWeek firstDayOfWeek) : base(info, intervalType, maxNoIntervals, firstDayOfWeek) { }
    protected override AggregatorDistribution CreateAggregator() => new();
    protected override void Record(Interval<AggregatorDistribution> interval, BucketedValue recordValue) => interval.Value.Record(recordValue);
    protected override byte[] SerializeAggregator(AggregatorDistribution item) => item.Serialize();
    protected override AggregatorDistribution DeserializeAggregator(byte[] bytes) => AggregatorDistribution.Deserialize(bytes);
}

/// <summary>
/// The counts per bucket of one interval: only the buckets with something in them, in order. So counting a number is a
/// lookup, a percentile one walk, and adding two together a merge. An interval that is over is kept as its bytes, a
/// quarter of the size, and read from them.
/// </summary>
public sealed class AggregatorDistribution : ICondensable {
    int[] _keys = [];
    long[] _counts = [];
    int _used;
    int _shift; // from a key to its place, where the last one was: right for every bucket with no gap between
    byte[]? _packed;
    public long Count { get; private set; }
    public double Min { get; private set; } = double.PositiveInfinity;
    public double Max { get; private set; } = double.NegativeInfinity;

    public void Record(double value) => Record(new BucketedValue(value, ValueBuckets.KeyOf(value)));
    public void Record(BucketedValue value) {
        if (_packed != null) unpack();
        var index = value.Key - _shift;
        if ((uint)index >= (uint)_used || _keys[index] != value.Key) {
            index = _keys.AsSpan(0, _used).BinarySearch(value.Key);
            if (index < 0) insert(index = ~index, value.Key);
            _shift = value.Key - index;
        }
        _counts[index]++;
        Count++;
        if (value.Value < Min) Min = value.Value;
        if (value.Value > Max) Max = value.Value;
    }
    void insert(int index, int key) {
        ensureRoom(_used + 1);
        Array.Copy(_keys, index, _keys, index + 1, _used - index);
        Array.Copy(_counts, index, _counts, index + 1, _used - index);
        _keys[index] = key;
        _counts[index] = 0;
        _used++;
    }
    void ensureRoom(int needed) {
        if (needed <= _keys.Length) return;
        var size = Math.Max(needed, Math.Max(4, _keys.Length + _keys.Length / 2));
        Array.Resize(ref _keys, size);
        Array.Resize(ref _counts, size);
    }
    public void Add(AggregatorDistribution other) {
        if (other.Count == 0) return;
        if (_packed != null) unpack();
        other = other.open();
        var shared = 0;
        for (int i = 0, j = 0; i < _used && j < other._used;) {
            var order = _keys[i].CompareTo(other._keys[j]);
            if (order == 0) shared++;
            if (order <= 0) i++;
            if (order >= 0) j++;
        }
        var total = _used + other._used - shared;
        ensureRoom(total);
        // from the back, so it merges in place
        for (int i = _used - 1, j = other._used - 1, at = total - 1; j >= 0; at--) {
            if (i >= 0 && _keys[i] >= other._keys[j]) {
                _counts[at] = _counts[i] + (_keys[i] == other._keys[j] ? other._counts[j--] : 0);
                _keys[at] = _keys[i--];
            } else {
                _counts[at] = other._counts[j];
                _keys[at] = other._keys[j--];
            }
        }
        _used = total;
        Count += other.Count;
        Min = Math.Min(Min, other.Min);
        Max = Math.Max(Max, other.Max);
    }

    /// <summary>
    /// The value <paramref name="percent"/> percent of the numbers are at or below, 50 the median: within 0.8%, and exact
    /// for one or two numbers and for the lowest and highest. Between two numbers it is as far between them as asked. NaN with none.
    /// </summary>
    public double Percentile(double percent, bool wholeNumbers = false) {
        if (Count == 0) return double.NaN;
        if (_packed != null) return open().Percentile(percent, wholeNumbers);
        var rank = Math.Clamp(percent, 0, 100) / 100 * (Count - 1);
        var lower = (long)rank;
        var value = valueAt(lower, wholeNumbers);
        var between = rank - lower;
        return between == 0 ? value : value + (valueAt(lower + 1, wholeNumbers) - value) * between;
    }
    double valueAt(long rank, bool whole) {
        if (rank <= 0) return Min;
        if (rank >= Count - 1) return Max;
        long below = 0;
        for (var i = 0; i < _used; i++) {
            below += _counts[i];
            if (below > rank) return Math.Clamp(ValueBuckets.Middle(_keys[i], whole), Min, Max);
        }
        return Max;
    }

    /// <summary>How many of the numbers are below each edge, the edges ascending. Of a <see cref="Copy"/>, as <see cref="CountOf"/> is.</summary>
    internal long[] CountsBelow(IReadOnlyList<double> edges, bool wholeNumbers) {
        var result = new long[edges.Count];
        long below = 0;
        var i = 0;
        for (var e = 0; e < edges.Count; e++) {
            double share = 0;
            while (i < _used && (share = ValueBuckets.ShareBelow(_keys[i], edges[e], wholeNumbers)) >= 1) below += _counts[i++];
            result[e] = i < _used ? below + (long)Math.Round(_counts[i] * share) : below;
        }
        return result;
    }
    internal long CountOf(int wholeNumber) {
        var index = _keys.AsSpan(0, _used).BinarySearch(ValueBuckets.KeyOf(wholeNumber));
        return index < 0 ? 0 : _counts[index];
    }
    internal IEnumerable<HistogramBar> Buckets() {
        var d = open();
        for (var i = 0; i < d._used; i++) yield return new(ValueBuckets.From(d._keys[i]), ValueBuckets.To(d._keys[i]), d._counts[i]);
    }
    /// <summary>A copy, open to be read more than once.</summary>
    internal AggregatorDistribution Copy() {
        var copy = new AggregatorDistribution();
        copy.Add(this);
        return copy;
    }

    public void Condense() {
        if (_packed != null || _used == 0) return;
        _packed = Serialize();
        (_keys, _counts, _used) = ([], [], 0);
    }
    public bool AcceptsValues => true; // one that comes late unpacks it
    void unpack() {
        var open = this.open();
        (_keys, _counts, _used, _packed) = (open._keys, open._counts, open._used, null);
    }
    // this, or what its bytes say, which are left as they are
    AggregatorDistribution open() {
        if (_packed == null) return this;
        var item = new AggregatorDistribution { Count = Count, Min = Min, Max = Max };
        using var br = new BinaryReader(new MemoryStream(_packed, headerBytes, _packed.Length - headerBytes));
        item._used = br.Read7BitEncodedInt();
        item._keys = new int[item._used];
        item._counts = new long[item._used];
        for (var i = 0; i < item._used; i++) {
            item._keys[i] = i == 0 ? br.ReadInt32() : item._keys[i - 1] + br.Read7BitEncodedInt();
            item._counts[i] = br.Read7BitEncodedInt64();
        }
        return item;
    }

    // ---- as bytes: the keys as the distance from the last, each with its count ----

    const byte formatVersion = 1;
    const int headerBytes = 1 + 8 + 8 + 8;
    internal byte[] Serialize() {
        if (_packed != null) return _packed;
        var ms = new MemoryStream(headerBytes + 8 + _used * 4);
        using (var bw = new BinaryWriter(ms)) {
            bw.Write(formatVersion);
            bw.Write(Count);
            bw.Write(Min);
            bw.Write(Max);
            bw.Write7BitEncodedInt(_used);
            if (_used > 0) bw.Write(_keys[0]);
            for (var i = 0; i < _used; i++) {
                if (i > 0) bw.Write7BitEncodedInt(_keys[i] - _keys[i - 1]);
                bw.Write7BitEncodedInt64(_counts[i]);
            }
        }
        return ms.ToArray();
    }
    internal static AggregatorDistribution Deserialize(byte[] bytes) {
        if (bytes[0] != formatVersion) throw new InvalidDataException("Unknown distribution format " + bytes[0] + ". ");
        return new() { Count = BitConverter.ToInt64(bytes, 1), Min = BitConverter.ToDouble(bytes, 9), Max = BitConverter.ToDouble(bytes, 17), _packed = bytes };
    }
}

/// <summary>How many numbers there were from <paramref name="From"/> up to <paramref name="To"/>. One of a single whole number has the two the same.</summary>
public sealed record HistogramBar(double From, double To, long Count);

/// <summary>
/// How the numbers of a column were spread in an interval or a range: a copy, taken when it was read. Its percentiles are
/// within 0.8%, and <see cref="Bars"/> is the histogram to draw.
/// </summary>
public sealed class Histogram {
    readonly AggregatorDistribution _counts;
    internal Histogram(AggregatorDistribution counts, bool wholeNumbers) {
        _counts = counts.Copy();
        WholeNumbers = wholeNumbers;
    }
    public bool WholeNumbers { get; }
    public long Count => _counts.Count;
    public double Min => _counts.Min;
    public double Max => _counts.Max;
    public double Median => Percentile(50);
    /// <summary>The value this percent of the numbers are at or below: 95 is what nineteen in twenty stay under.</summary>
    public double Percentile(double percent) => _counts.Percentile(percent, WholeNumbers);
    /// <summary>The numbers as they are counted: the buckets with something in them, none wider than 1/64 of its values.</summary>
    public IReadOnlyList<HistogramBar> Buckets => [.. _counts.Buckets()];

    /// <summary>
    /// The histogram in at most <paramref name="most"/> bars with round edges, one after the other, the empty ones too.
    /// They are equally wide, or, when that would put nearly everything in a few of them, as with durations, each wider
    /// than the last by about as much (10, 12.5, 16, 20, 25…). A few whole numbers get a bar each.
    /// </summary>
    public IReadOnlyList<HistogramBar> Bars(int most = 40) {
        if (Count == 0) return [];
        most = Math.Max(1, most);
        if (Min == Max) return [new(Min, Max, Count)];
        if (WholeNumbers && Math.Max(Max, -Min) < ValueBuckets.Exact && Max - Min + 1 <= most) {
            return [.. Enumerable.Range((int)Min, (int)(Max - Min) + 1).Select(n => new HistogramBar(n, n, _counts.CountOf(n)))];
        }
        var edges = Min >= 0 && Percentile(95) - Percentile(5) < (Max - Min) / 5 ? growingEdges(most) : evenEdges(most);
        var counts = _counts.CountsBelow(edges, WholeNumbers);
        (counts[0], counts[^1]) = (0, Count); // the bars reach past the lowest and the highest, whatever the rounding says
        return [.. Enumerable.Range(0, edges.Count - 1).Select(i => new HistogramBar(edges[i], edges[i + 1], counts[i + 1] - counts[i]))];
    }

    List<double> evenEdges(int most) {
        // no narrower than the buckets, which know nothing finer
        var least = Math.Max((Max - Min) / most, ValueBuckets.WidthAt(Math.Max(Math.Abs(Min), Math.Abs(Max))));
        if (WholeNumbers) least = Math.Max(1, least);
        var power = Math.Pow(10, Math.Floor(Math.Log10(least)));
        foreach (var factor in new[] { 1, 2, 5, 10, 20, 50 }) {
            var step = factor * power;
            if (step < least * (1 - 1e-9)) continue;
            var edges = new List<double>();
            for (var n = Math.Floor(Min / step + 1e-9); ; n++) {
                edges.Add(round(n * step));
                if (edges[^1] > Max) break;
            }
            if (edges.Count - 1 <= most) return edges;
        }
        return [Min, Math.BitIncrement(Max)];
    }

    // the standard series of preferred numbers: each step as much wider than the last, or a wider bar would look like a peak
    static readonly double[][] _steps = [[1, 1.25, 1.6, 2, 2.5, 3.15, 4, 5, 6.3, 8], [1, 1.6, 2.5, 4, 6.3], [1, 2, 5], [1, 3], [1]];
    List<double> growingEdges(int most) {
        var first = Min > 0 ? Min : _counts.Buckets().First(b => b.To > 0).From;
        for (var decades = 1; ; decades *= 2) {
            foreach (var steps in _steps) {
                if (decades > 1 && steps.Length > 1) continue;
                var edges = new List<double>();
                for (var power = (int)Math.Floor(Math.Log10(first)); edges.Count == 0 || edges[^1] <= Max; power += decades) {
                    foreach (var step in steps) {
                        var edge = round(step * Math.Pow(10, power));
                        if (WholeNumbers) edge = Math.Round(edge, MidpointRounding.AwayFromZero);
                        if (edges.Count > 0 && edge <= edges[^1]) continue;
                        if (edges.Count > 0 && edges[^1] <= first && edge <= first) edges.Clear(); // the last edge at or below the first number is where it starts
                        edges.Add(edge);
                        if (edge > Max) break;
                    }
                }
                if (Min == 0) edges.Insert(0, 0);
                if (edges.Count - 1 <= most || (steps.Length == 1 && decades > 512)) return edges;
            }
        }
    }
    // 0.3, not 0.30000000000000004
    static double round(double value) => double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
