using Microsoft.AspNetCore.Mvc;
using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;
using Relatude.DB.DataStores.Files;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.IO;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer.Settings;
using Relatude.DB.Email;
using Relatude.DB.FileToText;
using Relatude.DB.Imaging;
using Relatude.DB.IPLookup;
using Relatude.DB.SMS;
using Relatude.DB.Translation;
using Relatude.DB.Tasks;
using Relatude.DB.Web;
using System.Diagnostics;
using System.Reflection;

namespace Relatude.DB.NodeServer;
/// <summary>
/// A wrapper for a NodeStore instance with its settings and lifecycle management
/// </summary>
/// <param name="settings"></param>
/// <param name="server"></param>
public class NodeStoreContainer(NodeStoreContainerSettings settings, RelatudeDBServer server) : IDisposable {

    internal object _lock = new object();
    /// <summary>
    /// Serializes opening against closing. It is deliberately not <see cref="_lock"/>: an open holds
    /// this for the whole log replay, and <see cref="GetLogger"/> - which the admin UI polls to watch
    /// exactly that replay - must not block behind it.
    /// </summary>
    readonly object _openCloseLock = new();
    internal IStoreLogger? _logger;
    public NodeStore? Store { get; private set; }
    // set under _lock while a store is being built: no logger of its own may be opened on the log files then
    bool _building;

    /// <summary>
    /// The logger of this database: the store's, for as long as there is a store - open, opening, closed or
    /// failed, it holds the log files until it is disposed - and otherwise one of the container's own on the
    /// same files. Never both at once: two loggers in one process lock each other out of the files.
    /// </summary>
    public IStoreLogger GetLogger() {
        lock (_lock) {
            if (Store != null) return Store.Datastore.Logger;
            if (_datastoreBeingBuilt is { } building) return building.Logger;
            if (_building) throw new InvalidOperationException("\"" + settings.Name + "\" is starting: its logs can be read as soon as its store is up, in a moment. ");
            if (_logger == null) {
                _logger = new StoreLogger(getLoggerIO(), null, server.LogDefinitionsFor(settings), server.Log);
                // the same switches the open database would start with, so a closed one reports what
                // it will record rather than what an empty logger happens to hold
                var local = settings.LocalSettings;
                if (local?.LogRecording != null) _logger.ApplyRecordingSettings(local.LogRecording);
                if (local != null) _logger.MinDurationMsBeforeLogging = local.MinQueryDurationMsBeforeLogging;
            }
            return _logger;
        }
    }

    /// <summary>
    /// Drops the logger a closed database hands out, so the next one is built on the settings as they
    /// are now - a new short name, say, which moves where its log definitions are kept. An open
    /// database's logger is its store's, and changes at the next open.
    /// </summary>
    internal void ForgetStandaloneLogger() => disposeStandaloneLogger();
    // taken out under the lock, disposed outside it: closing a log waits for whoever is reading it, and
    // GetLogger must not wait with it
    void disposeStandaloneLogger(bool building = false) {
        IStoreLogger? logger;
        lock (_lock) {
            logger = _logger;
            _logger = null;
            if (building) _building = true;
        }
        try { logger?.Dispose(); } catch { }
    }

    public Datamodel? Datamodel { get; private set; }
    /// <summary>
    /// The model as the sources defined it, serialized right after it was loaded and before the
    /// store applied its index defaults to it. This is what the datamodel editor edits and what the
    /// model history records: a model that says exactly what the sources say, so writing it back
    /// does not turn every unset default into an explicit setting.
    /// </summary>
    public string? DatamodelAsLoadedJson { get; private set; }
    public RelatudeDBServer Server => server;
    public DataStoreStatus GetStatusAndActivity() {
        if (Store == null) return new DataStoreStatus(DataStoreState.Disposed, []);
        return Store.Datastore.GetStatus();
    }
    public bool IsOpen() => Store != null && Store.State == DataStoreState.Open;
    public bool IsOpenOrOpening() => Store != null && (Store.State == DataStoreState.Open || Store.State == DataStoreState.Opening);
    public NodeStoreContainerSettings Settings => settings;
    public void ApplyNewSettings(NodeStoreContainerSettings newSettings, bool reopenIfOpen) {
        lock (_openCloseLock) {
            var isOpen = IsOpenOrOpening();
            disposeCore();
            settings = newSettings;
            if (isOpen && reopenIfOpen && !server.IsShuttingDown) openCore();
        }
    }

    int _initializationCounter = 0;
    int _hasFailedCounter = 0;
    public bool HasInitialized => Interlocked.CompareExchange(ref _initializationCounter, 0, 0) > 0;
    public Exception? StartUpException = null;
    public DateTime? StartUpExceptionDateTimeUTC = null;
    public bool HasFailed => Interlocked.CompareExchange(ref _hasFailedCounter, 0, 0) > 0;

    // ---- an open in progress, as the admin UI watches it ----

    int _openingCounter = 0;
    DateTime? _openingSinceUtc;
    string? _openingStep;
    /// <summary>
    /// The store an open is building, from the moment it exists until it is handed out as
    /// <see cref="Store"/>. Building the mappers happens in between and can take seconds, and what
    /// the store says while it does is only readable through this.
    /// </summary>
    IDataStore? _datastoreBeingBuilt;
    /// <summary>The trace of the last store, kept when it was disposed: what it said before it closed or failed.</summary>
    TraceEntry[] _lastTrace = [];
    DateTime? _lastTraceUtc;

    /// <summary>
    /// True for the whole of an open, not only the part the store itself calls
    /// <see cref="DataStoreState.Opening"/>: before that the model is loaded and the mappers are built
    /// or read from disk, and in that time <see cref="Store"/> is still null - which on its own reads
    /// as closed.
    /// </summary>
    public bool IsOpening {
        get {
            var state = Store?.State;
            if (state == DataStoreState.Opening) return true;
            return Volatile.Read(ref _openingCounter) > 0 && state != DataStoreState.Open;
        }
    }
    /// <summary>When the open running now began, or null when none is.</summary>
    public DateTime? OpeningSinceUtc => IsOpening ? _openingSinceUtc : null;
    /// <summary>
    /// What the open is busy with, one line: set by this container for the steps before the store
    /// takes over, and left on the last of them while the store reports its own activities.
    /// </summary>
    public string? OpeningStep => IsOpening ? _openingStep : null;
    /// <summary>How far the store being opened says it is, or null before it has a say.</summary>
    public DataStoreOpeningStatus? GetOpeningProgress() {
        if (!IsOpening) return null;
        var datastore = Store?.Datastore ?? _datastoreBeingBuilt;
        return datastore?.GetOpeningStatus();
    }
    /// <summary>What the store being opened is doing, or null before it exists.</summary>
    public DataStoreStatus? GetOpeningActivity() {
        if (!IsOpening) return null;
        var datastore = Store?.Datastore ?? _datastoreBeingBuilt;
        return datastore?.GetStatus();
    }
    /// <summary>
    /// How the database stands, in the one word the admin UI shows: Opening for the whole of an open,
    /// Error when the last attempt failed, else the store's own state, or Closed without one.
    /// </summary>
    public string StateName {
        get {
            var state = Store?.State;
            if (state == DataStoreState.Open) return nameof(DataStoreState.Open);
            if (IsOpening) return nameof(DataStoreState.Opening);
            if (HasFailed) return nameof(DataStoreState.Error);
            return state?.ToString() ?? nameof(DataStoreState.Closed);
        }
    }
    /// <summary>
    /// The latest lines of the system trace, newest first. While there is a store - the one being
    /// opened included, before it is <see cref="Store"/> - they are its live trace; without one they
    /// are what the last store said before it was closed or failed to open, and
    /// <paramref name="keptUtc"/> says when that was.
    /// </summary>
    public TraceEntry[] GetTrace(int take, out DateTime? keptUtc) {
        var datastore = Store?.Datastore ?? _datastoreBeingBuilt;
        if (datastore != null) {
            keptUtc = null;
            return datastore.GetSystemTrace(0, take);
        }
        keptUtc = _lastTraceUtc;
        var kept = _lastTrace;
        return kept.Length <= take ? kept : kept[..take];
    }
    // the tracer lives in memory with the store and goes with it, so it is copied out on the way
    void keepTrace(IDataStore datastore) {
        try {
            _lastTrace = datastore.GetSystemTrace(0, 1000);
            _lastTraceUtc = DateTime.UtcNow;
        } catch { } // a trace that cannot be read is not a reason for a close to fail
    }
    // the store does not trace an exception thrown past it, so the reason an open stopped would
    // otherwise be missing from the very lines kept to explain it
    void keepFailure(Exception error) {
        var line = new TraceEntry(DateTime.UtcNow, SystemLogEntryType.Error, "The database could not be opened: " + error.Message, error.ToString());
        _lastTrace = [line, .. _lastTrace];
        _lastTraceUtc = DateTime.UtcNow;
    }

    public void DeleteAllStateAndIndexFiles() {
        var settingsLocal = settings.LocalSettings;
        if (settingsLocal == null) throw new Exception("LocalSettings is required for NodeStoreContainerSettings, RemoteSettings will be added later");
        var ioDatabase = server.GetOrNullIO(settings.IoDatabase);
        var ioIndexes = server.GetOrNullIO(settings.IoIndexes);
        var ioProvidersToClean = new List<IIOProvider>();
        if (ioDatabase != null) ioProvidersToClean.Add(ioDatabase);
        if (ioIndexes != null) ioProvidersToClean.Add(ioIndexes);
        foreach (var io in ioProvidersToClean) {
            io.DeleteFolderIfItExists([FileKeyUtility.IndexStoreFolderKey]);
            FileKeyUtility.State_DeleteAll(io);
            FileKeyUtility.MapperDll_GetAllFileKeys(io).ForEach(io.DeleteFileIfItExists);
            FileKeyUtility.Index_GetAll(io).ForEach(io.DeleteFileIfItExists);
        }
        // The index engines own their files on the local disk, in a folder that is not necessarily
        // below any of the IO providers above (PersistedValueIndexFolderPath can point anywhere),
        // so the loop alone can leave engine data behind - and this method exists to force a full
        // rebuild from the log. Deleting the whole folder covers every engine's folder at once,
        // those of engines no default points at any more included.
        var indexFolder = resolveIndexFolderPath(settingsLocal, getLocalDiskFolder(ioIndexes, ioDatabase));
        if (Directory.Exists(indexFolder)) Directory.Delete(indexFolder, true);
    }

    /// <summary>
    /// The local disk folder for the plugins that own their storage: the index engines, the sqlite
    /// queue store and the AI embedding cache all write real files instead of going through an
    /// <see cref="IIOProvider"/>. Prefers the index provider's folder, then the database provider's,
    /// and falls back to the server's data folder when neither is disk backed.
    /// </summary>
    string getLocalDiskFolder(IIOProvider? ioIndexes, IIOProvider? ioDatabase) {
        if (ioIndexes is IOProviderDisk indexDisk) return indexDisk.BaseFolder;
        if (ioDatabase is IOProviderDisk databaseDisk) return databaseDisk.BaseFolder;
        return server.DefaultSubDataFolderPath;
    }

    /// <summary>
    /// What the AI embedding cache and the services' answer caches (<see cref="ServiceCaches"/>) put in
    /// their file names, or null to keep the plain names. A database without disk storage - memory,
    /// blobs - falls back to the server's data folder (<see cref="getLocalDiskFolder"/>), which every
    /// such database shares and which is usually the default database's own folder too. A Native KV file
    /// is held by one at a time, so on one name the second database waited FileOpenRetry's 30 s per file
    /// at every open and then went without; there the files are named by the database's id. In a
    /// database's own folder, or the one <see cref="AIProviderSettings.FilePath"/> names, the files keep
    /// the names they always had, and with them what was paid for.
    /// </summary>
    string? cacheFileOwner(IIOProvider? ioIndexes, IIOProvider? ioDatabase) {
        if (!string.IsNullOrEmpty(settings.AISettings?.FilePath)) return null;
        if (ioIndexes is IOProviderDisk || ioDatabase is IOProviderDisk) return null;
        return settings.Id.ToString("N");
    }

    /// <summary>
    /// The folder the persisted index engines write to: <see cref="SettingsLocal.PersistedValueIndexFolderPath"/>
    /// when set, otherwise <paramref name="localDiskFolder"/>; a relative path is rooted against the
    /// server data folder, as for the queue store. Every engine gets its own folder below the
    /// returned path, named by its id (<see cref="EngineFolderPath"/>), which is what lets two
    /// engines of the same type share one index folder.
    /// </summary>
    string resolveIndexFolderPath(SettingsLocal local, string localDiskFolder) {
        var path = local.PersistedValueIndexFolderPath;
        if (string.IsNullOrEmpty(path)) path = localDiskFolder;
        if (!Path.IsPathRooted(path)) path = server.RootDataFolderPath.SuperPathCombine(InstallationFolders.Relative(server.RootDataFolderPath, path));
        return Path.Combine(path, FileKeyUtility.IndexStoreFolderKey);
    }
    /// <summary>The folder one engine writes to: its id, below the index folder. The engine keeps its
    /// own subfolder inside (nativekv, sqlite, lucene, textindex, vectorindex), as it always did.</summary>
    public static string EngineFolderPath(string indexPath, IndexEngineSettings engine) => Path.Combine(indexPath, engine.Id.ToString("N"));
    /// <summary>The native state store's folder: below the index folder, so the same storage rules apply to it.</summary>
    public static string StateStoreFolderPath(string indexPath) => Path.Combine(indexPath, "state");
    /// <summary>The factory for the state store, or null for the memory store. Runs once per data-store
    /// initialization, like the index engine factory, so it builds a fresh instance every time.</summary>
    public static Func<Relatude.DB.DataStores.StateStores.IStateStore>? CreateStateStoreFactory(SettingsLocal local, string indexPath, List<string> toLog) {
        if (local.StateStore != StateStoreEngine.Native) return null;
        var folder = StateStoreFolderPath(indexPath);
        var bytes = Math.Max(0, local.StateStoreMaxMemoryUsageInMb) * 1024L * 1024L;
        toLog.Add("State store: Native, " + local.StateStoreMaxMemoryUsageInMb + " MB (" + folder + ")");
        return () => new Relatude.DB.DataStores.StateStores.NativeKvStateStore(folder, bytes);
    }

    /// <summary>
    /// The folders the engines wrote to before each engine had a folder of its own: their subfolders
    /// sat directly below the index folder, one per engine type. Nothing reads them any more, and
    /// a folder that is never read still holds the whole index on disk, so they are deleted at the
    /// first open after the change. The indexes they held are rebuilt from the log - once.
    /// </summary>
    static readonly string[] legacyEngineFolders = [
        FileKeyUtility.IndexEngine_NativeKvFolderKey, FileKeyUtility.IndexEngine_SqliteFolderKey, FileKeyUtility.IndexEngine_LuceneFolderKey,
        FileKeyUtility.IndexEngine_TextIndexFolderKey, FileKeyUtility.IndexEngine_VectorIndexFolderKey, "vectorindex-hnsw",
    ];
    internal static void DeleteLegacyEngineFolders(string indexPath, List<string> toLog) {
        if (!Directory.Exists(indexPath)) return;
        foreach (var name in legacyEngineFolders) {
            var folder = Path.Combine(indexPath, name);
            if (!Directory.Exists(folder)) continue;
            Directory.Delete(folder, true);
            toLog.Add("Deleted the index engine folder \"" + name + "\" left from before each engine had its own folder; the indexes it held are rebuilt from the log. ");
        }
    }

    /// <summary>
    /// Builds the factory for this container's persisted index engines, or null when every index
    /// kind stays in memory (memory indexes persist themselves through state files).
    ///
    /// <para>Only the engines the three defaults name are created: an entry in the engine lists that
    /// nothing points at is configuration, not a running engine. The one case that is not simply "one
    /// engine per default" is SQLite text: the word indexes are FTS5 tables inside a SQLite database,
    /// so when the value default is SQLite too, a single instance fills both roles - registered under
    /// both ids - and all index data commits in one SQLite transaction (<see cref="IndexEngines"/>
    /// de-duplicates the lifecycle calls by reference); otherwise a standalone SQLite engine holds
    /// the word index tables on its own.</para>
    ///
    /// <para>The returned factory runs once per data-store initialization — which happens again when
    /// a bad state file forces a reload — so it must build fresh engine instances every time.
    /// Anything that can be resolved up front (paths, diagnostics) is done here instead, so a
    /// misconfigured path is reported by <see cref="Initialize"/> rather than from deep inside the
    /// data store constructor.</para>
    /// </summary>
    public static Func<IndexEngines>? CreateIndexEngineFactory(SettingsLocal local, string indexPath, bool hasAiProvider, Datamodel? datamodel, List<string> toLog) {
        local.ValidateIndexEngines(); // the data store checks too, but the message is better read here, before anything is created
        DeleteLegacyEngineFolders(indexPath, toLog);
        var value = local.DefaultValueEngine;
        var text = local.DefaultTextEngine;
        var vector = hasAiProvider ? local.DefaultVectorEngine : null;
        if (local.DefaultVectorIndex != Guid.Empty && !hasAiProvider)
            toLog.Add("Note: DefaultVectorIndex names an engine, but without AI settings there are no semantic indexes to put in it.");
        // a property asking to be persisted while its kind defaults to memory has no engine to go to
        // and stays in memory. That is a valid configuration, but silent - and an unexpectedly
        // in-memory index is hard to spot later:
        if (value == null && datamodel != null && datamodel.Properties.Values.Any(p => p.IndexType == IndexStorageType.Persisted))
            toLog.Add("Note: properties ask for a persisted value index while DefaultValueIndex is the memory index, so those indexes stay in memory.");
        if (text == null && datamodel != null && datamodel.Properties.Values.Any(p => p is StringPropertyModel s && s.TextIndexType == IndexStorageType.Persisted))
            toLog.Add("Note: properties ask for a persisted text index while DefaultTextIndex is the memory index, so those indexes stay in memory.");
        if (value == null && text == null && vector == null) {
            toLog.Add("Index engines: none. All indexes are in memory, persisted through state files.");
            return null;
        }
        toLog.Add("Index engines: value " + describe(value) + "; text " + describe(text) + "; vector " + (hasAiProvider ? describe(vector) : "none, no AI provider"));
        var sharedSqlite = value != null && text != null
            && IndexEngineTypes.Is(value.TypeName, IndexEngineTypes.Sqlite) && IndexEngineTypes.Is(text.TypeName, IndexEngineTypes.Sqlite);
        if (sharedSqlite && value!.MaxMemoryUsageInMb != text!.MaxMemoryUsageInMb)
            toLog.Add("Note: the value and text indexes share one SQLite database, which runs on the value engine's memory budget; the text engine's is not used.");
        return () => {
            var valueEngines = new List<(Guid, IValueIndexEngine)>();
            var textEngines = new List<(Guid, ITextIndexEngine)>();
            var vectorEngines = new List<(Guid, ISemanticIndexEngine)>();
            IValueIndexEngine? valueEngine = null;
            try {
                if (value != null) {
                    valueEngine = LateBindings.CreateValueIndexEngine(value, EngineFolderPath(indexPath, value));
                    valueEngines.Add((value.Id, valueEngine));
                }
                if (text != null) {
                    var textEngine = sharedSqlite
                        ? (ITextIndexEngine)valueEngine! // dual role: one database, one connection, one transaction
                        : LateBindings.CreateTextIndexEngine(text, EngineFolderPath(indexPath, text));
                    textEngines.Add((text.Id, textEngine));
                }
                if (vector != null) vectorEngines.Add((vector.Id, LateBindings.CreateVectorIndexEngine(vector, EngineFolderPath(indexPath, vector))));
                return new IndexEngines(valueEngines, textEngines, vectorEngines);
            } catch {
                // the engines built so far hold their files, and nothing else would close them
                var built = valueEngines.Select(e => (IDisposable)e.Item2).Concat(textEngines.Select(e => (IDisposable)e.Item2))
                    .Concat(vectorEngines.Select(e => (IDisposable)e.Item2)).Distinct(ReferenceEqualityComparer.Instance).Cast<IDisposable>();
                foreach (var engine in built) {
                    try { engine.Dispose(); } catch { }
                }
                throw;
            }
        };
        static string describe(IndexEngineSettings? engine) => engine == null ? "memory" : engine + " (" + engine.Id.ToString("N") + ")";
    }

    private IIOProvider getLoggerIO() {
        IIOProvider? ioLog = settings.IoLog.HasValue && settings.IoLog != Guid.Empty ? server.GetIO(settings.IoLog.Value) : null;
        if (ioLog == null) {
            ioLog = settings.IoDatabase.HasValue && settings.IoDatabase != Guid.Empty ? server.GetIO(settings.IoDatabase.Value) : null;
        }
        if (ioLog == null) throw new Exception("IoLog or IoDatabase is required for NodeStoreContainerSettings");
        return ioLog;
    }
    public void Initialize() {
        lock (_openCloseLock) initializeCore();
    }
    void initializeCore() {
        AIEngine? ai = null;
        ISMSProvider? sms = null;
        IEmailProvider? email = null;
        IImagingProvider? imaging = null;
        IFileToTextProvider? fileToText = null;
        ITranslationProvider? translation = null;
        IIPLookupProvider? ipLookup = null;
        IServiceAnswerCache? aiAnswers = null;
        IDataStore? datastore = null;
        IFileStore[]? fs = null;
        IQueueStore? queueStore = null;
        try {
            if (IsOpenOrOpening()) return;
            disposeCore();
            // before anything reads the log files: the store opens its own logger on them, and none other may be
            // opened until it has
            disposeStandaloneLogger(building: true);
            var local = settings.LocalSettings;
            if (local == null) throw new Exception("LocalSettings is required for NodeStoreContainerSettings, RemoteSettings will be added later");
            // the steps named here are what the admin UI says an open is doing until the store
            // exists and reports its own activities (see OpeningStep)
            server.RemoveRedundantOverrides(this);
            _openingStep = "Loading the datamodel";
            var datamodel = loadDatamodel();
            server.RaiseEventDatamodelInit(datamodel, settings);
            Datamodel = datamodel;
            DatamodelAsLoadedJson = DatamodelJson.Serialize(Datamodel);
            var ioDatabase = server.GetOrNullIO(settings.IoDatabase);
            var ioIndexes = server.GetOrNullIO(settings.IoIndexes);
            var ioSecondary = server.GetOrNullIO(settings.IoDatabaseSecondary);

            var localDiskFolder = getLocalDiskFolder(ioIndexes, ioDatabase);
            if (settings.FileStoreSettings != null) {
                foreach (var ioFilesSetting in settings.FileStoreSettings) {
                    if (!server.TryGetIO(ioFilesSetting.IoProviderId, out var ioFiles)) throw new Exception($"IO provider with id {ioFilesSetting.IoProviderId} not found for IoFiles setting.");
                    if (fs == null) fs = [];
                    switch (ioFilesSetting.StoreType) {
                        case FileStoreEngine.SingleFile: {
                                // one append-only container that never deletes: it cannot share copies,
                                // and its own format records an MD5 checksum per file. SameHashSameFile and
                                // HashAlgorithm are ignored rather than refused: a new store has them on by
                                // default, and the admin UI hides them once the layout is SingleFile
                                var fileKey = FileKeyUtility.FileStore_GetLatestFileKey(ioFiles);
                                fs = [.. fs, new SingleFileStore(ioFilesSetting.Id, ioFiles, fileKey)];
                            }
                            break;
                        case FileStoreEngine.MultiFile: {
                                fs = [.. fs, new MultiFileStore(ioFilesSetting.Id, ioFiles, ioFilesSetting.MultiFileFolderDepth, ioFilesSetting.SameHashSameFile, ioFilesSetting.HashAlgorithm)];
                            }
                            break;
                        default:
                            break;
                    }
                }
            }
            var ioBackup = server.GetOrNullIO(settings.IoBackup);
            var ioLog = server.GetOrNullIO(settings.IoLog);
            // the AI embedding cache's folder, which the services' answer caches share (ServiceCaches)
            var aiFolder = settings.AISettings?.FilePath;
            if (string.IsNullOrEmpty(aiFolder)) aiFolder = localDiskFolder;
            if (!string.IsNullOrEmpty(aiFolder) && !Path.IsPathRooted(aiFolder)) aiFolder = server.RootDataFolderPath.SuperPathCombine(InstallationFolders.Relative(server.RootDataFolderPath, aiFolder));
            var cacheOwner = cacheFileOwner(ioIndexes, ioDatabase); // one file per database in a shared folder
            List<string> cacheWarnings = [];
            // AI answers a request asks to keep (AIChatRequest.CacheAnswer), for the engine below and for an AI
            // application code calls itself (NodeStoreServices.WithAnswerCache), so there is one without AI settings too
            aiAnswers = ServiceCaches.Create(ServiceCacheType.Native, aiFolder, "completion", cacheOwner, cacheWarnings);
            if (settings.AISettings != null) {
                if (!Directory.Exists(aiFolder)) Directory.CreateDirectory(aiFolder!);
                // the Relatude service charges this installation's license, read at every call like
                // the SMS provider's below
                ai = AIProviderFactory.Create(settings.AISettings, aiFolder, () => server.Settings.ApiKey, cacheOwner, cacheWarnings, aiAnswers);
            }
            // Nothing in the database sends a message, so this is built for application code alone
            // (NodeStore.Services.SMS) and has no folder, cache or engine around it. It is resolved here all
            // the same, so a provider that cannot be built says so when the database opens rather
            // than the first time someone tries to send something. The Relatude service charges this
            // installation's license, read at every send so a new license key applies at once, and a
            // sender of the caller's own is checked with the license server before anything is posted.
            // That check is a lambda rather than the method itself because the databases open before
            // the server has its LicenseLogin.
            if (settings.SMSSettings != null) {
                sms = LateBindings.CreateSmsProvider(settings.SMSSettings, () => server.Settings.ApiKey,
                    (sender, cancellationToken) => server.LicenseLogin.CheckSmsSenderAsync(sender, cancellationToken));
            }
            // E-mail the same way, for application code alone (NodeStore.Services.Email): resolved when the
            // database opens, charged to this installation's license read at every send, and a sender of
            // the caller's own checked with the license server before anything is posted
            if (settings.EmailSettings != null) {
                email = LateBindings.CreateEmailProvider(settings.EmailSettings, () => server.Settings.ApiKey,
                    (sender, cancellationToken) => server.LicenseLogin.CheckEmailSenderAsync(sender, cancellationToken));
            }
            // Image AI, the text of files and translation, for application code alone as well
            // (NodeStore.Services.Imaging, .FileToText, .Translation). Unlike SMS they are there without settings: there is no sender to
            // choose, the hosted Relatude services need nothing but this installation's license, read
            // at every call like the SMS provider's, and nothing is charged until code calls them.
            // The settings are for a self-hosted service or a custom provider, which is resolved here
            // so a type that cannot be built says so when the database opens.
            imaging = LateBindings.CreateImagingProvider(settings.ImagingSettings, () => server.Settings.ApiKey);
            // The file-to-text provider takes the sound of a video with this database's file converters
            // (the built-in video converter), whose engine the store below creates: asked for when a video is read,
            // by which time the store is open.
            fileToText = LateBindings.CreateFileToTextProvider(settings.FileToTextSettings, () => server.Settings.ApiKey,
                () => (datastore as DataStoreLocal)?.FileConversion);
            translation = LateBindings.CreateTranslationProvider(settings.TranslationSettings, () => server.Settings.ApiKey);
            // who is behind a request, for code that logs traffic (NodeStore.Services.IPLookup); free, and
            // without a cache: what browsers report about an address changes after the first question. Its bot
            // check tags point at the server's info path, read when a tag is made, like the license key
            ipLookup = LateBindings.CreateIPLookupProvider(settings.IPLookupSettings, () => server.Settings.ApiKey, () => server.Settings.InfoUrlPath);
            // what the three services answered is kept on this machine, beside the AI embedding cache, so
            // the same question is not sent, nor paid for, twice. Custom providers get the cache as well.
            imaging = ServiceCaches.Wrap(imaging, settings.ImagingSettings?.CacheType ?? ServiceCacheType.Native, aiFolder, cacheOwner, cacheWarnings);
            fileToText = ServiceCaches.Wrap(fileToText, settings.FileToTextSettings?.CacheType ?? ServiceCacheType.Native, aiFolder, cacheOwner, cacheWarnings);
            translation = ServiceCaches.Wrap(translation, settings.TranslationSettings?.CacheType ?? ServiceCacheType.Native, aiFolder, cacheOwner, cacheWarnings);

            List<string> toLog = new();
            var indexFolderPath = resolveIndexFolderPath(local, localDiskFolder);
            var createIndexEngines = CreateIndexEngineFactory(local, indexFolderPath, ai != null, Datamodel, toLog);
            var createStateStore = CreateStateStoreFactory(local, indexFolderPath, toLog);

            if (local.PersistedQueueStoreEngine == PersistedQueueStoreEngine.Sqlite) {
                var queuePath = local.PersistedQueueStoreFolderPath;
                if (string.IsNullOrEmpty(queuePath)) queuePath = localDiskFolder;
                if (!Path.IsPathRooted(queuePath)) queuePath = server.RootDataFolderPath.SuperPathCombine(InstallationFolders.Relative(server.RootDataFolderPath, queuePath));
                toLog.Add("Queue path: " + queuePath);
                var queueKey = FileKeyUtility.Queue_GetFileKey("sqlite");
                var queueBaseFolder = queuePath;
                queuePath = Path.Combine([queuePath, .. queueKey]);
                // the queue file key is folder qualified (state/); sqlite does not create directories
                var queueDir = Path.GetDirectoryName(queuePath);
                if (!string.IsNullOrEmpty(queueDir) && !Directory.Exists(queueDir)) Directory.CreateDirectory(queueDir);
                // before the folder layout the queue file lived in the root of the queue folder;
                // it keeps its file name, so the legacy path is the base folder plus that name
                var legacyQueuePath = Path.Combine(queueBaseFolder, queueKey.FileName());
                if (File.Exists(legacyQueuePath) && !File.Exists(queuePath)) {
                    File.Move(legacyQueuePath, queuePath);
                    foreach (var suffix in new[] { "-wal", "-shm" }) {
                        if (File.Exists(legacyQueuePath + suffix) && !File.Exists(queuePath + suffix)) File.Move(legacyQueuePath + suffix, queuePath + suffix);
                    }
                }
                queueStore = LateBindings.CreateSqliteQueueStore(queuePath);
            }
            // the url manager owns the mapping between public URLs and content; when the factory
            // returns null the store falls back to the flat built-in TreeUrlManager ("/{address}")
            var urlManager = server?.Options?.CreateUrlManager?.Invoke(settings);

            _openingStep = "Starting the store and its indexes";
            var localStore = new DataStoreLocal(
                    Datamodel,
                    local,
                    ioDatabase,
                    fs,
                    ioBackup,
                    ioLog,
                    ai,
                    createIndexEngines,
                    queueStore,
                    ioSecondary,
                    ioIndexes,
                    QueryContext.MasterAdmin,
                    server?.Options?.FileConverters.ToArray(),
                    urlManager: urlManager,
                    createStateStore: createStateStore,
                    customLogDefinitions: server?.LogDefinitionsFor(settings)
                    );
            if (server != null) localStore.CriticalErrorWhileOpen += (description, error) => server.OnCriticalErrorWhileOpen(this, description, error);
            datastore = localStore;
            _datastoreBeingBuilt = datastore;
            Interlocked.Increment(ref _initializationCounter);
            //var runners = server.GetRegisteredTaskRunners(this);
            //foreach (var runner in runners) datastore.RegisterRunner(runner);
            foreach (var msg in toLog) {
                datastore.LogInfo(msg);
            }
            // a source that came out empty is allowed - it is a source nothing has been written into
            // yet - but it is also what a mistyped namespace or path looks like, and a model that
            // quietly lost its types would leave the stored nodes without them. So it is a warning.
            foreach (var notice in Datamodel.SourceNotices) datastore.LogWarning(notice);
            // an override that no longer fits the model is skipped rather than fatal, and two base types
            // that disagree fall back to the declaration - both silent unless they are logged
            foreach (var notice in Datamodel.OverrideNotices) datastore.LogWarning(notice);
            foreach (var warning in cacheWarnings) datastore.LogWarning(warning);
            // read from the index folder, or generated and compiled when the model changed - which
            // is most of an open when there is little to replay
            _openingStep = "Preparing the object mappers";
            // db.Settings: the custom settings the application registers, this database's and the server's
            Store = new NodeStore(datastore, sms, imaging, fileToText, translation, ipLookup, server?.CustomSettings.SourceFor(settings.Id), email, aiAnswers);
            _datastoreBeingBuilt = null;
            server?.RaiseEventStoreInit(this, Store);
        } catch {
            _datastoreBeingBuilt = null;
            if (Store == null && datastore != null) {
                // built but never handed out: nothing else would close the files it opened (the
                // log, the indexes), and the next attempt would find them held. It owns the AI
                // engine from here on, and disposes it with everything else.
                try { datastore.Dispose(); } catch { }
                keepTrace(datastore);
            } else if (Store == null) {
                // no store took them over: the queue's database and the file stores are closed here or not at all
                try { ai?.Dispose(); } catch { }
                try { queueStore?.Dispose(); } catch { }
                foreach (var store in fs ?? []) {
                    try { store.Dispose(); } catch { }
                }
            }
            // the store never took ownership, so nothing else will close their http clients
            if (Store == null) {
                try { sms?.Dispose(); } catch { }
                try { email?.Dispose(); } catch { }
                try { imaging?.Dispose(); } catch { }
                try { fileToText?.Dispose(); } catch { }
                try { translation?.Dispose(); } catch { }
                try { ipLookup?.Dispose(); } catch { }
                try { aiAnswers?.Dispose(); } catch { } // the engine's provider does not own it
            }
            Interlocked.Increment(ref _hasFailedCounter);
            throw;
        } finally {
            lock (_lock) _building = false;
        }
    }
    public void Open() {
        lock (_openCloseLock) {
            // an open that lands after the shutdown has disposed the other databases would leave this
            // one open, and unflushed, for the rest of the process
            if (server.IsShuttingDown) throw new InvalidOperationException("The server is shutting down, \"" + settings.Name + "\" was not opened. ");
            openCore();
        }
    }
    void openCore() {
        Interlocked.Increment(ref _openingCounter);
        _openingSinceUtc = DateTime.UtcNow;
        _openingStep = "Starting";
        // what the last store said belongs to the last store: from here on the trace is this open's
        _lastTrace = [];
        _lastTraceUtc = null;
        try {
            var sw = Stopwatch.StartNew();
            if (Store == null) initializeCore();
            Store!.Datastore.LogInfo($"NodeStore initialized in {sw.ElapsedMilliseconds.To1000N()}ms, opening... ");
            if (Store == null) throw new Exception("Datastore is not initialized. ");
            _openingStep = "Reading the state and replaying the log";
            try {
                Store.Datastore.Open(false, false);
            } catch {
                disposeCore();
                throw;
            }
            Store!.Datastore.LogInfo($"NodeStore ready in a total of {sw.ElapsedMilliseconds.To1000N()}ms.");
            server.RaiseEventStoreOpen(this, Store);
            ModelEditor.DatamodelDrafts.RecordOpen(this); // the model history; never throws
            // it opened, so whatever stopped it last time is no longer what is wrong with it - and
            // that includes the failure count, or a database that opened at the second attempt (a
            // file another process held a moment too long) reads as failed for as long as it is up
            StartUpException = null;
            StartUpExceptionDateTimeUTC = null;
            Interlocked.Exchange(ref _hasFailedCounter, 0);
        } catch (Exception error) {
            // kept, not only counted: an open asked for by hand leaves the container in Error, and
            // without the reason the admin UI has a red dot and nothing to say about it. The auto
            // open path records the same two fields (see RelatudeDBServer.autoOpenContainer)
            StartUpException = error;
            StartUpExceptionDateTimeUTC = DateTime.UtcNow;
            Interlocked.Increment(ref _hasFailedCounter);
            keepFailure(error);
            throw;
        } finally {
            Interlocked.Decrement(ref _openingCounter);
        }
    }
    public void CloseIfOpen() {
        lock (_openCloseLock) {
            var store = Store; // captured: disposing nulls it, and the event needs the store
            if (store == null) return;
            disposeCore();
            server.RaiseEventStoreClose(this, store);
        }
    }
    /// <summary>
    /// Closes the container as part of a host shutdown, and reports whether there was anything to
    /// close. Waits up to <paramref name="waitForOpening"/> for an <see cref="Open"/> that is still
    /// running: the data store only flushes on dispose if it reached the Open state, and disposing it
    /// during the log replay pulls the WAL and the indexes out from under the opening thread. When the
    /// wait runs out it disposes anyway - a half-opened store has nothing to flush, and the log replay
    /// on the next start covers whatever the opening thread was in the middle of.
    /// </summary>
    public bool CloseForShutdown(TimeSpan waitForOpening) {
        var ms = (int)Math.Clamp(waitForOpening.TotalMilliseconds, 0, int.MaxValue);
        if (!Monitor.TryEnter(_openCloseLock, ms)) {
            server.Log("\"" + settings.Name + "\" is still opening after " + (ms / 1000d).To1000N() + " s, closing it anyway.");
            disposeCore(); // best effort, racing the opening thread
            return true;
        }
        try {
            var store = Store;
            if (store == null) return false;
            disposeCore();
            server.RaiseEventStoreClose(this, store);
            return true;
        } finally {
            Monitor.Exit(_openCloseLock);
        }
    }
    Datamodel loadDatamodel() {
        var dm = new Datamodel();
        if (settings.DatamodelSources != null) {
            foreach (var source in settings.DatamodelSources) {
                try {
                    loadDatamodelSource(dm, source);
                } catch (Exception ex) {
                    var name = string.IsNullOrEmpty(source.Name) ? source.Id.ToString() : source.Name;
                    var msg = $"Failed to load the datamodel source \"{name}\" ({source.Type}"
                        + (string.IsNullOrEmpty(source.Reference) ? "" : $", reference \"{source.Reference}\"") + $"): {ex.Message}";
                    throw new Exception(msg, ex);
                }
            }
        }
        // the database's overrides - the SETTINGS file's with the DATA file's merged over them - ride
        // along unapplied: the store applies them as it opens, while the model the editor gets keeps them
        // apart from the types it writes back into the sources
        dm.Overrides = OverridesFile.Read(server);
        return dm;
    }
    /// <summary>Where this database keeps its datamodel overrides: the SETTINGS file every installation has, and the DATA file of this one.</summary>
    public DatamodelOverridesFile OverridesFile => DatamodelOverridesFile.For(server, settings);
    /// <summary>Held while the overrides files are written - by an activation, or by moving overrides into
    /// SETTINGS - so neither writes over what the other just wrote.</summary>
    internal readonly object OverridesWriteLock = new();
    /// <summary>
    /// Held while a datamodel is activated (<see cref="ModelEditor.DatamodelActivator"/>), so two activations never
    /// interleave. Code that reads the active model, changes it and activates the result holds it around all three,
    /// or it would activate over a model made active meanwhile.
    /// </summary>
    public object ActivationLock { get; } = new();
    /// <summary>
    /// A fresh model from the configured sources, with the types application code registers
    /// (OnDatamodelInit) - exactly what a (re)open would start from, without opening anything. Used
    /// by the datamodel editor to compare against and to verify what it wrote.
    /// </summary>
    internal Datamodel LoadDatamodelFromSettings() {
        var dm = loadDatamodel();
        server.RaiseEventDatamodelInit(dm, settings);
        return dm;
    }
    void loadDatamodelSource(Datamodel dm, DatamodelSource source) {
        DatamodelSourceLoader.Load(dm, source, server.RootDataFolderPath, id => server.TryGetIO(id, out var io) ? io : null);
    }
    public void Dispose() {
        lock (_openCloseLock) disposeCore();
    }
    void disposeCore() {
        if (Store != null) {
            var datastore = Store.Datastore;
            Store.Dispose();
            keepTrace(datastore); // after the dispose, which may still have something to say
            Store = null;
            Datamodel = null;
        }
        // the standalone logger a closed container hands out holds the log files open; a soft restart
        // drops the whole container, so leaving it behind leaks both the logger and its file handles
        disposeStandaloneLogger();
    }
}
