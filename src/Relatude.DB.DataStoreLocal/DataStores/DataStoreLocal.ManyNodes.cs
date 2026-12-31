using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;

namespace Relatude.DB.DataStores;

// Questions about very many nodes at once, answered from what is in memory and in the indexes.
public sealed partial class DataStoreLocal {
    public SingleVersions? GetSingleVersions(IReadOnlyList<Guid> nodeIds, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            requireAdminOfMany(ctx);
            var ids = new int[nodeIds.Count];
            for (var i = 0; i < ids.Length; i++) if (_guids.TryGetId(nodeIds[i], out int id)) ids[i] = id;
            var of = _definition.NodeTypeIndex.SingleVersionsOf(ids, out var versions);
            return new(ids, of, versions);
        } finally {
            _lock.ExitReadLock();
        }
    }
    public IndexedValues? GetIndexedValues(Guid propertyId, int[] ids, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        enterReadLock(ctx);
        try {
            validateDatabaseState();
            requireAdminOfMany(ctx);
            return _definition.Properties.TryGetValue(propertyId, out var property) && property is IManyValuesProperty many ? many.ReadMany(ids) : null;
        } finally {
            _lock.ExitReadLock();
        }
    }
    void requireAdminOfMany(QueryContext ctx) {
        if (!writerOf(ctx).IsAdmin) throw new UnauthorizedAccessException("What the store knows of many nodes at once is for administrators, as it is not checked who may read each. ");
    }
}
