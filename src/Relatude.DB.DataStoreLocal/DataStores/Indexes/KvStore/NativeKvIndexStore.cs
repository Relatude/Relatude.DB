using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Datastores.Indexes.BTreeIndex;
using Relatude.DB.IO;
namespace Relatude.DB.DataStores.Indexes.KvStore;

/// <summary>An index that may hold its values in memory (see <see cref="ValueColumn{T}"/>), to be let go when the trees change under it.</summary>
internal interface IColumnHolder {
    void DropColumn();
}

public class NativeKvIndexStore : ValueIndexEngineBase {
    readonly BPlusTreeStorageEngine _fileStorage;
    readonly ISortedIntIndex<string> _settings;
    readonly string? _kvFolder;
    readonly string? _filePath;
    readonly string? _openRecoveryNotice;
    readonly Dictionary<string, byte[]>? _pendingFacetSets; // sidecar sections awaiting their index, see FacetSetsFile
    readonly Dictionary<string, IValueIdsCachePersistence> _cachePersistableIndexes = [];
    long _lastPersistedCacheTimestamp = 0;
    enum SettingKey : int {
        WalId = 1,
    }
    readonly Action<string>? _log;
    long _budgetBytes;
    const long _builtInBytes = 48L * 1024 * 1024; // what the engine has when no budget is given
    readonly Lock _columnBytesLock = new();
    long _columnBytes;
    /// <summary>
    /// <paramref name="maxMemoryBytes"/> bounds what the engine spends on its page cache and on
    /// published-but-not-durable pages, two thirds to one; negative keeps the built-in sizes. It is
    /// a budget, not an allocation: a small store never grows into it, and 0 asks for the smallest
    /// caches the pager runs with.
    /// </summary>
    public NativeKvIndexStore(string? folderPath, Action<string>? log = null, long maxMemoryBytes = -1, NativeKvOpenOptions? open = null) {
        string? filePath;
        if (log == null) {
            log = (msg) => {
                Console.WriteLine("IndexStore: " + msg);
            };
        }
        _log = log;
        open ??= NativeKvOpenOptions.For(folderPath);
        if (folderPath != null) {
            _kvFolder = Path.Combine(folderPath, FileKeyUtility.IndexEngine_NativeKvFolderKey);
            if (!Directory.Exists(_kvFolder)) Directory.CreateDirectory(_kvFolder);
            filePath = Path.Combine(_kvFolder, FileKeyUtility.IndexEngine_NativeKvFileKey);
        } else {
            filePath = null;// memory only
        }
        const long minBytes = 256L * 1024; // a handful of pages: the pager needs some room to work in at all
        var options = maxMemoryBytes < 0
            ? new BPlusTreeEngineOptions() {
                PageCacheBytes = 16L * 1024 * 1024, // 16 MB
                PendingWriteBytes = 32L * 1024 * 1024, // 32 MB
                ValueCacheEntries = 0,
            }
            : new BPlusTreeEngineOptions() {
                PageCacheBytes = Math.Max(minBytes, maxMemoryBytes / 3 * 2),
                PendingWriteBytes = Math.Max(minBytes, maxMemoryBytes / 3),
                ValueCacheEntries = 0,
            };
        _budgetBytes = maxMemoryBytes;
        _fileStorage = NativeKvFileRecovery.Open(filePath, options, Name, open, out _openRecoveryNotice, out _filePath);
        if (_openRecoveryNotice != null) log(_openRecoveryNotice);
        if (filePath != null && open is { MemoryMap: false, MemoryMapNote: { } note }) log(Name + " writes its file without memory mapping: " + note + ".");
        try {
            _settings = _fileStorage.OpenOrCreateSortedIntIndex<string>("settings");
            if (_kvFolder != null) _pendingFacetSets = FacetSetsFile.TryRead(Path.Combine(_kvFolder, FileKeyUtility.IndexEngine_FacetSetsFileKey), _fileStorage.GetTimestamp(), _log, out _lastPersistedCacheTimestamp);
        } catch {
            _fileStorage.Dispose(); // nothing else would close the file before the next open in this process
            throw;
        }
    }
    protected override IValueIndex<T> CreateValueIndex<T>(SetRegister sets, string id, string friendlyName, PropertyType type, out bool justCreated) {
        var index = new NativeKvValueIndex<T>(id, this, _fileStorage, sets, friendlyName);
        justCreated = index.PersistedTimestamp == 0;
        _cachePersistableIndexes[id] = index;
        if (_pendingFacetSets != null && _pendingFacetSets.Remove(id, out var section)) {
            try { ((IValueIdsCachePersistence)index).LoadCachedSets(section); } catch { } // stale or corrupt section: stay cold
        }
        return index;
    }
    protected override IStringArrayIndex CreateStringArrayIndex(SetRegister sets, string id, string friendlyName, PropertyType type, out bool justCreated) {
        var index = new NativeKvStringArrayIndex(id, this, _fileStorage, sets, friendlyName);
        justCreated = index.PersistedTimestamp == 0;
        return index;
    }
    protected override IGuidArrayIndex CreateGuidArrayIndex(SetRegister sets, string id, string friendlyName, PropertyType type, out bool justCreated) {
        var index = new NativeKvGuidArrayIndex(id, this, _fileStorage, sets, friendlyName);
        justCreated = index.PersistedTimestamp == 0;
        return index;
    }
    protected override IIntArrayIndex CreateIntArrayIndex(SetRegister sets, string id, string friendlyName, PropertyType type, out bool justCreated) {
        var index = new NativeKvIntArrayIndex(id, this, _fileStorage, sets, friendlyName);
        justCreated = index.PersistedTimestamp == 0;
        return index;
    }
    protected override void BeginTransactionCore() => _fileStorage.BeginTransaction();
    // Publish only: readers see the commit immediately, but the durable meta is written first in
    // MakeDurableCore — which the data store calls right after a successful WAL flush. A crash
    // between the two rolls the engine back to the last durable point, which is always at or behind
    // the durable WAL, so the indexes can never durably contain transactions the log is missing.
    protected override void CommitTransactionCore(long timestamp) => _fileStorage.PublishTransaction(timestamp);
    // deep: shadow paging needs the data pages on disk before the meta page that points at them, and
    // only a deep flush orders them; without it a lost machine or share leaves a meta over missing pages
    protected override void MakeDurableCore() => _fileStorage.MakeDurable(deepDiskFlush: true);
    protected override void RollbackTransactionCore() {
        dropColumns(); // what was written since the transaction began is undone in the trees alone
        _fileStorage.RollbackTransaction();
    }
    void dropColumns() {
        foreach (var index in _cachePersistableIndexes.Values) (index as IColumnHolder)?.DropColumn();
    }
    /// <summary>
    /// Room for the values of an index held as a column (see <see cref="ValueColumn{T}"/>), taken from the page cache so the
    /// engine keeps to its budget; false past a third of it. Most of the pages it replaces are those the column was read from.
    /// </summary>
    internal bool TryReserveForColumns(long bytes) {
        lock (_columnBytesLock) {
            if (_columnBytes + bytes > (_budgetBytes < 0 ? _builtInBytes : _budgetBytes) / 3) return false;
            _columnBytes += bytes;
            applyBudget();
            return true;
        }
    }
    internal void ReleaseFromColumns(long bytes) {
        if (bytes == 0) return;
        lock (_columnBytesLock) {
            _columnBytes -= bytes;
            applyBudget();
        }
    }
    void applyBudget() {
        if (_budgetBytes >= 0) _fileStorage.SetMemoryBudget(_budgetBytes - _columnBytes);
    }
    protected override Guid ReadWalFileId() {
        if (_settings.TryGetValue((int)SettingKey.WalId, out var s) && Guid.TryParse(s, out var walFileId)) return walFileId;
        return Guid.Empty;
    }
    protected override void WriteWalFileId(Guid walFileId, long? timestamp) {
        // A one-off durable engine transaction; when no timestamp is given, keep the current one.
        _fileStorage.BeginTransaction();
        try {
            _settings.Set((int)SettingKey.WalId, walFileId.ToString());
            _fileStorage.CommitTransaction(timestamp ?? _fileStorage.GetTimestamp(), deepDiskFlush: true);
        } catch {
            // roll back so the engine transaction is not left open, which would make every later
            // BeginTransaction fail and wedge the store
            try { _fileStorage.RollbackTransaction(); } catch { /* best effort: the original error is rethrown */ }
            throw;
        }
    }
    public override void MarkCorrupt(string reason) {
        _log?.Invoke(Name + ": " + reason + " It is rebuilt from the log on the next open.");
        NativeKvFileRecovery.MarkCorrupt(_filePath, reason);
    }
    public override string? OpenRecoveryNotice => _openRecoveryNotice;
    /// <summary>The file in use, or null for a memory only engine: a later generation when the first was held at an open.</summary>
    public string? FilePath => _filePath;
    /// <summary>Whether the file is memory-mapped right now.</summary>
    public bool IsMemoryMapped => _fileStorage.IsMemoryMapped;
    public override long GetTimestamp() => _fileStorage.GetTimestamp();
    public override long? GetMemoryUsage() => _fileStorage.GetMemoryUsage() + Interlocked.Read(ref _columnBytes);
    public override (long Count, string UnitPlural)? GetMemoryCount() => (_fileStorage.GetMemoryPageCount(), "pages");
    public override long GetMemoryBudget() => _budgetBytes;
    public override bool TrySetMemoryBudget(long bytes) {
        lock (_columnBytesLock) {
            _budgetBytes = bytes;
            applyBudget();
        }
        dropColumns(); // there may be room for more of them now, or for fewer
        return true;
    }
    public override long GetTotalDiskSpace() => _fileStorage.GetTotalDiskSpace();
    public override void OptimizeDisk() {
        // The KV engine has no separate compaction step.
    }
    protected override void DeleteUnopenedIndexesCore() {
        // Every value index opened this session (and the settings index) is open in the engine,
        // so this only deletes KV indexes that have left the schema.
        _fileStorage.DeleteUnopenedIndexes();
    }
    protected override void ResetAllDataCore() {
        // DeleteAll keeps the opened indexes (including settings) as empty, uncataloged definitions;
        // the base re-persists the WAL id and a timestamp of 0 immediately after this returns.
        _fileStorage.DeleteAll();
        NativeKvFileRecovery.ClearCorruptFlag(_filePath); // the reset already discarded what the flag asked to discard
    }
    public override void SaveIndexCaches(bool force) {
        if (_kvFolder != null) {
            var timestamp = GetTimestamp();
            var isCacheOutOfDate = timestamp > _lastPersistedCacheTimestamp;
            var anyCacheDirty = _cachePersistableIndexes.Values.Any(i => i.AreThereNewUnsavedCachedSets);
            if (isCacheOutOfDate || anyCacheDirty || force) {
                var filePath = Path.Combine(_kvFolder, FileKeyUtility.IndexEngine_FacetSetsFileKey);
                try {
                    if (File.Exists(filePath)) File.Delete(filePath);
                    FacetSetsFile.Write(filePath, timestamp, _cachePersistableIndexes.Values, _log);
                    _lastPersistedCacheTimestamp = timestamp;
                } catch { }
            }
        }
    }
    public override void ResetIndexCaches() {
        if (_kvFolder != null) {
            var filePath = Path.Combine(_kvFolder, FileKeyUtility.IndexEngine_FacetSetsFileKey);
            try {
                if (File.Exists(filePath)) File.Delete(filePath);
            } catch { }
            // NB: _cachePersistableIndexes stays as is - indexes register once at open
            // (CreateValueIndex), so unregistering them here would silently disable every
            // later sidecar save for the rest of the process lifetime
            _lastPersistedCacheTimestamp = 0;
        }
    }
    protected override void DisposeCore() {
        SaveIndexCaches(false);
        _fileStorage.Dispose();
    }
}
