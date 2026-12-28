using Relatude.DB.DataStores.Sets;

namespace Relatude.DB.DataStores.Indexes;

internal sealed class PlainSortKeys<T>(ValueByIdMap<T> values, Func<T, long> number, bool descending) : SortKeys where T : notnull {
    public static PlainSortKeys<T>? Of(ValueByIdMap<T> values, long stateId, bool descending)
        => NumberOf<T>() is { } number ? new(values, number, descending) { StateId = stateId, Descending = descending } : null;
    public override void Fill(ReadOnlySpan<int> ids, Span<long> keys) {
        for (var i = 0; i < ids.Length; i++) {
            if (!values.TryGetValue(ids[i], out var value)) keys[i] = long.MaxValue;
            else keys[i] = descending ? -number(value) : number(value);
        }
    }
}
