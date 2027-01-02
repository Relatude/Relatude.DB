using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Files;
using Relatude.DB.FileConversion;
using Relatude.DB.IO;
using Relatude.DB.Query;
using Relatude.DB.Tasks;
using Relatude.DB.Transactions;
using Relatude.DB.Web;
using System.Diagnostics.CodeAnalysis;
using Relatude.DB.Query.Data;

namespace Relatude.DB.DataStores;

public interface IDataStore : IDisposable {

    // Exposed and access controlled
    Task<TransactionResult> ExecuteAsync(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null);
    TransactionResult Execute(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null);
    QueryContext QueryContext { get; }
    void SetDefaultQueryContext(QueryContext ctx);
    /// <summary>What verifies and reads the passwords of the store's password properties with the database's keys;
    /// null on a store that does not have them, such as a remote one.</summary>
    IPasswordProtector? Passwords => null;
    NodeDataRevision[] GetRevisions(Guid nodeId, QueryContext? ctx = null);
    object? Query(string query, IEnumerable<Parameter> parameters, QueryContext? ctx = null);
    Task<object?> QueryAsync(string query, IEnumerable<Parameter> parameters, QueryContext? ctx = null);
    Task<INodeDataExternal> GetAsync(Guid id, QueryContext? ctx = null);
    Task<IEnumerable<INodeDataExternal>> GetAsync(IEnumerable<int> __ids, QueryContext? ctx = null);
    Task<INodeDataExternal> GetAsync(int id, QueryContext? ctx = null);
    int GetId(Guid id);
    Guid GetGuid(int id);
    INodeDataExternal Get(Guid id, QueryContext? ctx = null);
    INodeDataExternal Get(int id, QueryContext? ctx = null);
    INodeDataExternal Get(NodeKey id, QueryContext? ctx = null);
    bool TryGet(Guid id, [MaybeNullWhen(false)] out INodeDataExternal nodeData, QueryContext? ctx = null);
    bool TryGet(int id, [MaybeNullWhen(false)] out INodeDataExternal nodeData, QueryContext? ctx = null);
    bool TryGetGuid(int id, out Guid guid, QueryContext? ctx = null);
    IEnumerable<INodeDataExternal> Get(IEnumerable<int> __ids, QueryContext? ctx = null);
    IEnumerable<INodeDataExternal> Get(IEnumerable<Guid> __ids, QueryContext? ctx = null);

    bool TryGetValue<T>(PropertyPath path, [MaybeNullWhen(false)] out T value, QueryContext? ctx = null);
    T GetValue<T>(PropertyPath path, QueryContext? ctx = null);

    bool Exists(int id, QueryContext? ctx = null);
    bool Exists(Guid id, QueryContext? ctx = null);
    bool ExistsAndIsType(Guid id, Guid nodeTypeId, QueryContext? ctx = null);
    bool ContainsRelation(Guid relationId, Guid from, Guid to, bool fromTargetToSource, QueryContext? ctx = null);
    INodeDataExternal[] GetRelatedNodesFromPropertyId(Guid propertyId, Guid from, QueryContext? ctx = null);
    bool TryGetRelatedNodeFromPropertyId(Guid propertyId, Guid from, [MaybeNullWhen(false)] out INodeDataExternal node, QueryContext? ctx = null);
    int GetRelatedCountFromPropertyId(Guid propertyId, Guid from, QueryContext? ctx = null);
    /// <summary>
    /// The ids of the nodes related to a node that the context reads, in the relation's order: read access, publication,
    /// deletion, culture and hidden types filter them as they filter a query. <see cref="GetAllRelatedNodeIdsFromRelationId"/>
    /// reads the relation as it is.
    /// </summary>
    IEnumerable<Guid> GetRelatedNodeIdsFromRelationId(Guid relationId, Guid from, bool fromTargetToSource, QueryContext? ctx = null);

    // Exposed, but not Access Controlled
    /// <summary>
    /// The ids of every node related to a node, in the relation's order, whatever their meta says: drafts, nodes marked
    /// deleted and nodes no reader may read among them. For code that works on the store's structure, as a URL manager
    /// does, not for what a reader is shown.
    /// </summary>
    IEnumerable<Guid> GetAllRelatedNodeIdsFromRelationId(Guid relationId, Guid from, bool fromTargetToSource);
    bool TryGetNodeType(Guid id, out Guid nodeTypeId);
    Guid GetNodeType(Guid id);
    Guid GetNodeType(int id);
    Guid GetNodeType(NodeKey id);
    Dictionary<NodeKey, Guid> GetNodeType(IEnumerable<NodeKey> ids);

    bool TryGetNodeMeta(Guid id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null);
    bool TryGetNodeMeta(int id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null);
    bool TryGetNodeMeta(NodeKey id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null);

    bool TryGetAddress(Guid id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null);
    bool TryGetAddress(int id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null);
    bool TryGetAddress(NodeKey id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null);

    bool TryGetNodeIdFromAddress(string address, out Guid nodeId);
    bool TryGetNodeIdFromAddress(string address, out Guid nodeId, out string? cultureCode);
    bool TryGetNodeIdFromAddress(string address, out int nodeId);
    bool TryGetNodeIdFromAddress(string address, out int nodeId, out string? cultureCode);
    bool TryGetNodeDataFromAddress(string address, [MaybeNullWhen(false)] out INodeDataExternal nodeData);

    /// <summary>Every node holding this address (several nodes may share an address when a url manager allows it).</summary>
    NodeKeyWithCulture[] GetNodeIdsFromAddress(string address);
    /// <summary>True when giving this node this address produces a complete URL that collides with no other node's URL. Decided by the url manager; without one, addresses must be globally unique.</summary>
    bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address);
    /// <summary>Whether URLs are built along this relation, and whether the parent is its source (see <see cref="IUrlManager.IsParentRelation"/>).</summary>
    bool IsUrlParentRelation(Guid relationId, out bool parentIsSource) {
        parentIsSource = false;
        return false;
    }
    /// <summary>Rewrites the internal rdb: link tokens in an HTML or Markdown value to public URLs.</summary>
    string ExternalizeContentLinks(string content, QueryContext? ctx = null);
    /// <summary>Rewrites resolvable public URLs in an HTML or Markdown value to internal id-based rdb: link tokens that survive renames. External links are left untouched.</summary>
    string InternalizeContentLinks(string content, QueryContext? ctx = null);
    /// <summary>The rdb: link token of a node, or of a node inside an embedded property: what an HTML or Markdown value stores for a link to it.</summary>
    string GetContentLink(NodePath node);
    /// <summary>The rdb: link token of a file, or with an adjustment of a variant of it.</summary>
    string GetContentLink(PropertyPath property, FileAdjustmentBase? adjustment = null);
    /// <summary>What an rdb: link token points at. False when it is not one; true says nothing of whether the target still exists.</summary>
    bool TryParseContentLink(string link, [MaybeNullWhen(false)] out UrlKeys result);

    bool CanConvert(FileFormat from, FileFormat to);
    bool CanConvert(PropertyPath propertyPath, FileAdjustmentBase adj, QueryContext? ctx = null);

    /// <summary>
    /// Whether the words held by a string property can be counted over a set of nodes - what a word
    /// cloud of a result set needs (<see cref="Query.Data.IWordSource"/>). It takes a property
    /// indexed by words whose text index can walk its own terms, which the memory and native text
    /// indexes can and an engine of one's own may not, so this is a question about the database
    /// and not about any one query. Ask it before offering such a view: the answer is the same for
    /// every result set, and it never changes while the database is open.
    /// </summary>
    bool CanCountWords(Guid propertyId, QueryContext? ctx = null);
    /// <summary>
    /// About how long counting the words of a property would take right now (<see cref="IWordSource.Words"/>),
    /// whatever the result set: the cost of a count is the size of the index, not of the set. An
    /// estimate that leans towards slow, for deciding whether to run a count without being asked
    /// to; zero when the property cannot be counted at all (<see cref="CanCountWords"/>).
    /// </summary>
    TimeSpan EstimateWordCountDuration(Guid propertyId, WordCountOptions options, QueryContext? ctx = null);

    string GetUrl(NodeKey nodeKey, bool absolute = false, QueryContext? ctx = null);
    string GetUrl(NodePath nodePath, bool absolute = false, QueryContext? ctx = null);
    string GetUrl(PropertyPath propertyPath, bool absolute = false, QueryContext? ctx = null);
    string GetUrl(PropertyPath propertyPath, FileAdjustmentBase adj, bool absolute = false, QueryContext? ctx = null);

    bool TryParseUrl(string url, [MaybeNullWhen(false)] out UrlKeys result, QueryContext? ctx = null);
    bool TryParseUrlForContent(string url, [MaybeNullWhen(false)] out UrlContent result, int maxWaitMs = -1, QueryContext? ctx = null, bool firstInQueue = false);
    Task<UrlContent> GetUrlContentAsync(UrlKeys keys, int maxWaitMs = -1, QueryContext? ctx = null, bool firstInQueue = false);

    Task<Stream> GetFileStream(string url, int maxWait, QueryContext? ctx = null, bool firstInQueue = false);
    Task<StateAndStream> GetFileStreamAndState(string url, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false);
    Task<Stream> GetFileStream(PropertyPath propertyPath, QueryContext? ctx = null);
    Task<Stream> GetFileStream(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false);
    Task<StreamAndValue> GetFileStreamAndValue(PropertyPath propertyPath, QueryContext? ctx = null);
    Task<StateAndStream> GetFileStreamAndState(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false);
    /// <summary>
    /// As <see cref="GetFileStreamAndState(PropertyPath, FileAdjustmentBase, int, QueryContext?, bool)"/>, for an adjustment a URL
    /// names, which anyone may ask for: it starts no conversion that costs credits. A transcript (<see cref="FileAdjustmentTranscript"/>)
    /// is served when it is made or being made, and otherwise answered with its status, nothing queued. What a site's file
    /// route calls; a store that makes no such conversions answers as GetFileStreamAndState.
    /// </summary>
    Task<StateAndStream> GetFileStreamAndStateForUrl(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false)
        => GetFileStreamAndState(propertyPath, adj, maxWait, ctx, firstInQueue);
    bool TryGetConversionInfo(PropertyPath propertyPath, FileAdjustmentBase adj, bool queueConversionIfNotRequested, [MaybeNullWhen(false)] out FileConversionProgressInfo progressInfo, QueryContext? ctx = null, bool firstInQueue = false);
    bool IsFileReady(PropertyPath propertyPath, FileAdjustmentBase adj, bool requestIfNot, QueryContext? ctx = null, bool firstInQueue = false);
    void EnsureConversionRequested(PropertyPath propertyPath, FileAdjustmentBase adj, QueryContext? ctx = null, bool firstInQueue = false);
    FileConversions GetConversions(QueryContext? ctx = null);
    Task CancelAllConversions(bool permanently, QueryContext? ctx = null);
    Task CancelConversion(Guid conversionId, bool permanently, QueryContext? ctx = null);
    void ClearAllCachedConversions(QueryContext? ctx = null);
    void ClearAllCachedConversionsErrors(QueryContext? ctx = null);

    // Internal not controlled
    void LogInfo(string text, string? details = null, bool replace = false);
    void LogWarning(string text, string? details = null);
    void LogError(string description, Exception error);
    void Log(SystemLogEntryType type, string text, string? details = null, bool replace = false);
    TraceEntry[] GetSystemTrace(int skip, int take);
    DateTime GetLatestSystemTraceTimestamp();
    Datamodel Datamodel { get; }
    DataStoreState State { get; }
    DataStoreStatus GetStatus();
    DataStoreOpeningStatus GetOpeningStatus();
    long RegisterActvity(DataStoreActivityCategory category, string? description = null, int? percentageProgress = null);
    long RegisterChildActvity(long parentId, DataStoreActivityCategory category, string? description = null, int? percentageProgress = null);
    void UpdateActivity(long activityId, string? description = null, int? percentageProgress = null);
    void UpdateActivityProgress(long activityId, int? percentageProgress = null);
    void DeRegisterActivity(long activityId);
    AIEngine AI { get; }
    bool HasAIEngine { get; }
    IStoreLogger Logger { get; }
    TaskQueue TaskQueue { get; }
    TaskQueue? TaskQueuePersisted { get; }
    /// <summary>
    /// 0-100: how much of the machine background task processing is allowed to take. It sets how long
    /// a round of the queue may start batches, how often rounds happen, and how busy the database has to be
    /// before a round steps aside. The database starts at <c>LocalSettings.TaskQueueSpeed</c> and follows it
    /// when it changes; setting this changes the speed until then, without saving anything.
    /// </summary>
    int TaskQueueThrottle { get; set; }
    void EnqueueTask(TaskData task, string? groupKey = null);
    void RegisterRunner(ITaskRunner runner);
    /// <summary>
    /// The jobs of this database: work it knows by name - its own, and the ones the application registers -
    /// and the scheduler that runs them at the times <c>LocalSettings.Schedules</c> sets.
    /// </summary>
    Jobs Jobs { get; }

    // File handling
    Task<FileValue> FileUploadAsync(PropertyPath target, IIOProvider source, string[] sourceFileKey, string? fileName = null, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null);
    Task<FileValue> FileUploadAsync(PropertyPath target, Stream source, string fileName, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null);
    /// <summary>
    /// Uploads many files at once, each into its own file property: every file's bytes stored, then all of them put in
    /// in one transaction, where FileUploadAsync takes a transaction a file. A file the context's user may not write, or
    /// whose property is no file, is answered with its error and its bytes are not stored. Should the transaction be
    /// refused, the files are put in one transaction each, so one node refused leaves the others. Answers a result per
    /// file in the order given. This default uploads them one by one, as a store that does not say otherwise does.
    /// </summary>
    async Task<FileUploadResult[]> FileUploadManyAsync(IReadOnlyList<FileUpload> files, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) {
        var results = new FileUploadResult[files.Count];
        for (var i = 0; i < files.Count; i++) {
            try {
                results[i] = new(await FileUploadAsync(files[i].Target, files[i].Source, files[i].FileName, maxWaitForMetaUpdate, ctx), null);
            } catch (Exception error) when (error is not OperationCanceledException) {
                results[i] = new(null, error);
            }
        }
        return results;
    }
    Task FileDeleteAsync(PropertyPath target, QueryContext? ctx = null);
    Task<FileValue> FileDownloadAsync(PropertyPath target, Stream outStream, QueryContext? ctx = null);
    /// <summary>
    /// Copies files from file properties to others, all of them in one transaction: each target gets the
    /// source's file, with its name and what was read from it (size, meta, extracted text). A file kept once per
    /// content (a store with SameHashSameFile) in the store the target property uses is shared, not copied;
    /// any other is streamed into the target's store. Answers the targets' new values in the order given:
    /// null where the source holds no file, or one that could not be read, which leaves that target as it was.
    /// A target node that is not there fails the transaction, as any write to it does. The copies are
    /// TransactionData.CopyFile actions, which any transaction can hold (NodeFileCopyAction).
    /// </summary>
    Task<FileValue?[]> FileCopyAsync(IReadOnlyList<(PropertyPath From, PropertyPath To)> files, QueryContext? ctx = null);
    /// <summary>The bytes behind a file value, whatever property it was read from - an older version
    /// of a node in the transaction log, say, whose file is still in the store because replacing a
    /// file leaves the old one behind. The value carries the store it is in.</summary>
    Task<Stream> GetFileStream(FileValue value);
    /// <summary>
    /// Where the bytes behind a file value lie on this machine's drive, when they lie there as they are (a store of
    /// files on a local disk): for a tool that reads a file by its path, such as ffmpeg. Read it, never write it. False
    /// for a store elsewhere or one that keeps files otherwise; read <see cref="GetFileStream(FileValue)"/> then.
    /// </summary>
    bool TryGetLocalFilePath(FileValue value, [MaybeNullWhen(false)] out string path) {
        path = null;
        return false;
    }
    /// <summary>
    /// What the context's user may write of a node, by the database's write access, for an interface to offer only what
    /// it may; every write is checked whatever this says. Null for a node the store does not have, and from a store that
    /// does not say (one elsewhere).
    /// </summary>
    NodeWriteRights? GetWriteRights(Guid nodeId, QueryContext? ctx = null) => null;
    /// <summary>What the context's user may write of nodes of a type, as <see cref="GetWriteRights"/> says of a node.</summary>
    TypeWriteRights? GetTypeWriteRights(Guid nodeTypeId, QueryContext? ctx = null) => null;
    /// <summary>The same for nodes made in a collection, whose groups come before the database's where a type names none.</summary>
    TypeWriteRights? GetTypeWriteRights(Guid nodeTypeId, Guid collectionId, QueryContext? ctx = null) => GetTypeWriteRights(nodeTypeId, ctx);
    /// <summary>
    /// Where a new node of a type may go at the end of a relation, by the relation's rules
    /// (<see cref="RelationModel.GetDefaultRelationsRules"/>) seen from both its ends. In a tree the site is the closest one
    /// above it there, and only places in it count; else it is the new node's own. With no site, each place is judged by
    /// the rules of the site it is in. Answered from memory, reading no node.
    /// </summary>
    /// <param name="max">How many places to a page.</param>
    /// <param name="from">Where the page begins: <see cref="RelationPlaces.Next"/> of the page before it.</param>
    /// <param name="rules">Rules to go by in place of the relation's own, as those of a datamodel not in use yet (<see cref="Datamodel.TryReadRules"/>).</param>
    RelationPlaces GetRelationPlaces(Guid nodeTypeId, Guid propertyId, Guid siteId = default, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null)
        => throw new NotSupportedException("This store does not say where the rules of a relation let a node go. ");
    /// <summary>
    /// Which of the nodes one may be related to at the end of a relation, as <see cref="GetRelationPlaces"/> judges it: one of
    /// the type that is not made yet, or the node given, as when it is moved.
    /// </summary>
    /// <param name="leads">Also whether a place is somewhere below each of them, for a tree that shows the way to places alone.</param>
    RelationFit[] FitsRelationRules(Guid nodeTypeId, Guid propertyId, IReadOnlyList<Guid> others, Guid nodeId = default, Guid siteId = default, bool leads = false, QueryContext? ctx = null, RelationRules? rules = null)
        => throw new NotSupportedException("This store does not say where the rules of a relation let a node go. ");
    /// <summary>
    /// The links there are at a type's end of a relation that the type's own rules have no place for: made before the rule,
    /// or by code, as the database links freely. Of nodes of the type, and of the types inheriting its rules, a page at a time.
    /// </summary>
    RelationsOutside GetRelationsOutsideRules(Guid nodeTypeId, Guid propertyId, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null)
        => throw new NotSupportedException("This store does not say where the rules of a relation let a node go. ");
    /// <summary>
    /// What of a relation's links would break these limits: nothing takes such links away, as a limit holds for new ones, so
    /// this is for whoever is about to set one. Of every node, whoever asks.
    /// </summary>
    RelationLimitBreak[] GetRelationLimitBreaks(Guid relationId, int maxCountTo, int maxCountFrom, bool disallowCircularReferences)
        => throw new NotSupportedException("This store does not say what breaks the limits of a relation. ");
    /// <summary>
    /// The cultures in the order a reader falls back in: the installation's (the cultures' ranks, then the order they
    /// were made in), or with a collection the order for the nodes in it, its own list first. Empty where the store
    /// cannot say.
    /// </summary>
    Guid[] GetCultureFallbackOrder(Guid collectionId = default) => [];
    /// <summary>
    /// Which of the nodes have one version alone, and its type and meta: from memory, so that a list of a million nodes
    /// can be judged without reading them. Whoever may read them, so it is for administrators. Null from a store that
    /// cannot say.
    /// </summary>
    SingleVersions? GetSingleVersions(IReadOnlyList<Guid> nodeIds, QueryContext? ctx = null) => null;
    /// <summary>
    /// What the index of a property has for nodes named by their numbers (<see cref="SingleVersions.Ids"/>), each once. It
    /// holds published versions alone. For administrators. Null for a property with no such index: one that is not
    /// indexed, a list, a relation.
    /// </summary>
    IndexedValues? GetIndexedValues(Guid propertyId, int[] ids, QueryContext? ctx = null) => null;
    /// <summary>Whether the store still holds the file this value names.</summary>
    Task<bool> FileExistsAsync(FileValue value);
    Task<bool> IsFileUploadedAndAvailableAsync(PropertyPath target, QueryContext? ctx = null);
    FileValue? UpdateFileMetaIfNotSet(PropertyPath propertyPath, Guid fileId, BasicFileMeta meta, QueryContext? ctx = null);
    void UseFileAnalysisProviders(Relatude.DB.Imaging.IImagingProvider? imaging, Relatude.DB.FileToText.IFileToTextProvider? fileToText);
    /// <summary>What translates transcripts for <see cref="FileConversion.FileAdjustmentTranscript.TranslateTo"/>; a store without one translates none.</summary>
    void UseTranscriptTranslation(Relatude.DB.Translation.ITranslationProvider? translation) { }
    /// <summary>What reads transcripts aloud for <see cref="FileConversion.FileAdjustmentVoiceOver"/>; a store without one makes no voice-overs.</summary>
    void UseVoiceOver(Relatude.DB.Voice.IVoiceProvider? voice) { }
    /// <summary>
    /// Forgets that a conversion failed, and one it is made from, so it is made at the next asking rather than an hour after
    /// it failed. Does nothing to one that is made, or being made.
    /// </summary>
    void ClearFailedConversion(PropertyPath propertyPath, FileConversion.FileAdjustmentBase adj, QueryContext? ctx = null) { }
    int QueueMissingFileAnalyses(IEnumerable<Guid>? nodeTypeIds = null);
    /// <summary>The analyses the file property wants of the file it holds, those done, and those the database can do here.</summary>
    FileAnalysisState GetFileAnalyses(PropertyPath propertyPath, FileValue value);
    /// <summary>
    /// Analyses the file a property holds, in the version the context reads, now rather than in the background, and keeps
    /// what is found with it: the kinds asked for that the database can do (its providers, the file's type), at once.
    /// Without <paramref name="force"/> one done before is not done again, and what was set by hand stays (a title, a
    /// focus point, a crop mode); with it, it is done again and replaces them. An analysis of the same file under way
    /// (the background queue's) is waited for rather than paid for twice.
    /// </summary>
    Task<FileAnalysisReport> AnalyseFileAsync(PropertyPath propertyPath, FileAnalysisKinds kinds, bool force = false, QueryContext? ctx = null, CancellationToken cancellationToken = default);
    /// <summary>
    /// As <see cref="AnalyseFileAsync(PropertyPath, FileAnalysisKinds, bool, QueryContext?, CancellationToken)"/>, telling
    /// <paramref name="progress"/> how far each analysis has come: the text of a recording or a video step by step (its
    /// sound taken out, sent, transcribed). A store that tells nothing (one elsewhere) analyses as the overload without it.
    /// An analysis of the same file already under way, which this one waits for, tells nothing.
    /// </summary>
    Task<FileAnalysisReport> AnalyseFileAsync(PropertyPath propertyPath, FileAnalysisKinds kinds, bool force, QueryContext? ctx, IProgress<FileAnalysisProgress>? progress,
        CancellationToken cancellationToken = default) => AnalyseFileAsync(propertyPath, kinds, force, ctx, cancellationToken);

    Task<Guid> InitiateMultipartUploadAsync(PropertyPath propertyPath, string fileName, QueryContext? ctx = null);
    Task AppendMultipartUploadAsync(Guid fileId, byte[] data, int length);
    Task<FileValue> FinalizeMultipartUploadAsync(Guid fileId, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null);
    Task CancelMultipartUpload(Guid fileId);
    bool FileStoreSupportsMultipartUploads(PropertyPath propertyPath);

    long GetLastTimestampID();
    /// <summary>
    /// The last timestamp handed out, read without the store lock, so it answers while a transaction runs -
    /// and may be that transaction's. For status displays; take <see cref="GetLastTimestampID"/> before
    /// changes you may want to delete again.
    /// </summary>
    long PeekLastTimestamp();
    Task MaintenanceAsync(MaintenanceAction actions);
    void Maintenance(MaintenanceAction actions);
    /// <summary>Drops the cached nodes the store can read again: those cached before <see cref="Datamodel.ValueFactories"/> was set hold generic values.</summary>
    void ClearNodeCache() { }
    void SaveIndexStates(bool forceRefresh = false, bool nodeSegmentsOnly = false);
    DataStoreInfo GetInfo();
    Task<DataStoreInfo> GetInfoAsync();
    void Open(bool ThrowOnBadLogFile = false, bool ignoreStateFileLoadExceptions = true);
    void Close();

    void RefreshLock(Guid lockId);
    Task<Guid> RequestGlobalLockAsync(double lockDurationInMs, double maxWaitTimeInMs);
    Task<Guid> RequestLockAsync(Guid nodeId, double lockDurationInMs, double maxWaitTimeInMs);
    Task<Guid> RequestLockAsync(int nodeId, double lockDurationInMs, double maxWaitTimeInMs);
    void ReleaseLock(Guid lockId);
    IIOProvider IO { get; }
    IIOProvider IOIndex { get; }
    IIOProvider IOBackup { get; }
    void RewriteStore(bool hotSwapToNewFile, string[] newLogFileKey, IIOProvider? destinationIO = null);
    /// <summary>The same, with how the file written is kept: encrypted or plain (see <see cref="LogCopyEncryption"/>).
    /// A file the store goes on with (a hot swap) is always kept as its log is set to be.</summary>
    void RewriteStore(bool hotSwapToNewFile, string[] newLogFileKey, IIOProvider? destinationIO, LogCopyEncryption? encryption) => RewriteStore(hotSwapToNewFile, newLogFileKey, destinationIO);
    /// <summary>A copy of the whole log, kept encrypted or plain as said (see <see cref="LogCopyEncryption"/>).</summary>
    void CopyStore(string[] newLogFileKey, IIOProvider? destinationIO, LogCopyEncryption? encryption) => CopyStore(newLogFileKey, destinationIO);
    string? CancelRunningRewriteIfAny();
    void CopyStore(string[] newLogFileKey, IIOProvider? destinationIO = null);
    int DeleteOldLogs();
    void SetTimestamp(long timestamp);
    long Timestamp { get; }

    // Reverting: rolling the database back to an earlier log timestamp. Two forms exist.
    //
    // The revert window is the cheap, planned form: BeginRevertWindow marks the current position
    // and suspends everything that would persist state past it (engine durability, state
    // snapshots, log rewrites), so RollbackRevertWindow only truncates the log tail and reloads.
    // CommitRevertWindow keeps the changes and resumes normal persistence. Intended for
    // experiments, tests and seeding: begin, mutate freely, then keep or discard.
    //
    // DeleteTransactionsAfter is the general, unplanned form: it works against any timestamp
    // (e.g. one remembered before the changes) but may have to reset and rebuild whatever
    // persisted state has advanced past it — state snapshot, memory index files, index engines —
    // which on a large database means a full replay of the log. Both forms permanently remove the
    // deleted transactions from the log, as if they never happened; file store content uploaded by
    // deleted transactions is not removed and becomes orphaned.

    /// <summary>The active revert window, or null when none is.</summary>
    RevertWindowInfo? RevertWindow { get; }
    /// <summary>
    /// Marks the current log position as a rollback target and suspends engine durability, state
    /// snapshots and log rewrites until the window ends. Returns the window's timestamp. With
    /// <paramref name="saveStateFirst"/> (the default) the state snapshot is written first, so a
    /// later rollback reloads from the snapshot instead of replaying the log. Only one window can
    /// be active; closing the store ends the window as a commit.
    /// </summary>
    long BeginRevertWindow(bool saveStateFirst = true);
    /// <summary>Ends the revert window keeping every change made inside it, and makes the engines durable again.</summary>
    void CommitRevertWindow();
    /// <summary>
    /// Ends the revert window by permanently deleting every transaction made inside it: the log is
    /// truncated back to the window's position and the store reloads. An engine that persists
    /// per transaction is reset and rebuilt from the log; the deferring engines reopen at the
    /// window start without a rebuild.
    /// </summary>
    DeleteTransactionsResult RollbackRevertWindow();
    /// <summary>
    /// Permanently deletes every transaction with a timestamp after <paramref name="afterTimestamp"/>
    /// (take it from <see cref="GetLastTimestampID"/> before making changes). The log is truncated
    /// and the store reloads; any persisted state that has advanced past the timestamp is reset and
    /// rebuilt from the remaining log, which on a large database can be slow. With
    /// <paramref name="dryRun"/> nothing is changed and the result reports what would be deleted.
    /// </summary>
    DeleteTransactionsResult DeleteTransactionsAfter(long afterTimestamp, bool dryRun = false);

    /// <summary>
    /// Finds strictly older versions of a node, newest first, read directly from the transaction
    /// log files on every call (nothing is cached). Every write of a node appends the full node to
    /// the log together with the position of its previous version, so history is followed by chain
    /// rather than by scan — one read per write. A version is a save, listed at the time of it: the write an
    /// indexing task makes after it, of the search text, the vector or the links indexed of the same values, is no
    /// version of its own and does not count towards <paramref name="maxCount"/>. The primary log covers the versions since the
    /// last log rewrite; a secondary backup log survives rewrites and extends the reach. The
    /// current version is not included, deleted nodes are not supported, relations are not part of
    /// node data, and versions written in the pre-chain log format (before the file was created or
    /// rewritten under log format 1001) are not reachable.
    /// </summary>
    NodeVersionData[] FindOlderVersions(Guid nodeId, int maxCount = 100, QueryContext? ctx = null);

    // ---- the change history: a time index of the log kept by the history reader, administrators only ----

    /// <summary>
    /// Whether the change history is on, where it is read from, how far back it reaches and how far it has got.
    /// A store that keeps none answers <see cref="LogHistoryStatus.NotSupported"/>. Anyone may ask.
    /// </summary>
    LogHistoryStatus GetLogHistoryStatus() => LogHistoryStatus.NotSupported;

    // ---- the words of searches: stop words by language, and replacements ----

    /// <summary>The stop words and replacements in force, and how the word indexes stand to them.</summary>
    SearchWordsState GetSearchWords() => throw new NotSupportedException("This store keeps no search words. ");
    /// <summary>
    /// Sets the stop words and replacements. In force at once: a stop word added is left out of searches and of
    /// what is indexed from now on; one taken off stays left out until <see cref="RebuildWordIndexes"/>, as the
    /// indexes lack it. The store keeps them with its indexes.
    /// </summary>
    SearchWordsState SetSearchWords(SearchWords words) => throw new NotSupportedException("This store keeps no search words. ");
    /// <summary>
    /// Makes every word index again from the stored text, with the stop words as they are. Nothing reads or
    /// writes meanwhile. <paramref name="progress"/> is told the share done, 0 to 1.
    /// </summary>
    void RebuildWordIndexes(Action<double>? progress = null) => throw new NotSupportedException("This store has no word indexes to make again. ");
    /// <summary>
    /// Starts counting every query the store runs and every node it reads, until <see cref="EndBasicCountMetric"/>: a rough
    /// measure of one request's work, as what runs beside it is counted too. A store that does not count (one elsewhere)
    /// answers zeros.
    /// </summary>
    void StartBasicCountMetric() { }
    /// <summary>Ends a count <see cref="StartBasicCountMetric"/> started, answering it; zeros when another overlapped it.</summary>
    BasicCountMetric EndBasicCountMetric() => BasicCountMetric.None;
    /// <summary>
    /// A page of the changes made to the database, newest first, as the log holds them: who changed which version of
    /// which node when, and the links made and taken away. Read from the history index, which follows the log a few
    /// seconds behind; names and changed properties are read from the log for the page alone
    /// (<see cref="LogChangeQuery.WithDetails"/>). Refused for anyone but an administrator.
    /// </summary>
    LogChangePage ReadLogChanges(LogChangeQuery query, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no change history. ");
    /// <summary>How much changed when, in bars by hour, day, week or month, split by kind, type, person, language or site. Administrators only.</summary>
    LogActivity AnalyseLogChanges(LogActivityQuery query, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no change history. ");
    /// <summary>
    /// A node as one save left it, by the save's log timestamp, from wherever the log holds it - older log files too,
    /// which <see cref="FindOlderVersions"/> does not reach. A save that deleted the node gives the node as it was.
    /// Null when the history does not know the save or its log file is gone. Administrators only. With
    /// <paramref name="revisionId"/> the version is that revision of the node as the save left it (the node itself when it
    /// had no revisions then; null when it had revisions but not that one), else the one the context reads.
    /// </summary>
    NodeVersionData? FindVersionAt(Guid nodeId, long timestamp, QueryContext? ctx = null, Guid? revisionId = null) => throw new NotSupportedException("This store keeps no change history. ");
    /// <summary>Throws the history index away and builds it again from the log, in the background. Administrators only.</summary>
    void RebuildLogHistory(QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no change history. ");
    TextExtract[] GetTextExtract(IEnumerable<int> ids, TextIndexType indexType);

    // ---- the link index: what each published version links to, in its references and in its HTML and Markdown ----

    /// <summary>
    /// The links of a node, read from its values: of the version the context reads, or of the revision named, a draft
    /// too. Each says where it is and what it points at, a node or a URL; whether the target exists it does not say.
    /// Needs no index. Empty for a node the reader may not read.
    /// </summary>
    /// <summary>Whether a URL is one of this site's, as its URL manager says: a path from the root, or an address at one of its hosts.</summary>
    bool IsOwnUrl(string url) => Web.UrlUtil.IsRootRelative(url);
    NodeLink[] GetLinksFrom(Guid nodeId, QueryContext? ctx = null, Guid? revisionId = null) => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>
    /// The nodes that hold a mirror of the node: an inner node, in any of their versions and at any depth of their
    /// embedded lists, that shows the content of one of this node's embedded properties (<see cref="INodeData.MirrorOf"/>).
    /// Those the context reads. Kept in memory with every write, so it is exact, and answers for a node that is gone
    /// too: what still names it. Where in a host its mirrors are is read off the host. A store that keeps no mirror
    /// index throws, as an empty answer would say no node shows it.
    /// </summary>
    Guid[] GetMirrorHosts(Guid nodeId, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no mirror index. ");
    /// <summary>
    /// Where the mirrors of the node are: the path of every inner node that shows the content of one of its embedded
    /// properties, at any depth of the lists, each place where a node shows it twice. The hosts are those
    /// <see cref="GetMirrorHosts"/> answers, each walked in the version the context reads, so a mirror held only by
    /// another version of a host is not among them. A store that keeps no mirror index throws.
    /// </summary>
    NodePath[] GetMirrors(Guid nodeId, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no mirror index. ");
    /// <summary>
    /// The nodes with a published version, in any language, that links to the node: by a reference, or by a stored link
    /// to it, to an inner node of it or to a file of it. Those the context reads. From the link index, which the
    /// indexing task keeps a few seconds behind the writes (<see cref="GetLinkIndexStatus"/>).
    /// </summary>
    Guid[] GetLinkSources(Guid targetNodeId, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>The same for a URL, compared as the index holds it (<see cref="LinkUrl.Normalize"/>).</summary>
    Guid[] GetLinkSources(string url, QueryContext? ctx = null) => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>The URLs published versions link to, in order, with how many nodes link to each; those starting with <paramref name="prefix"/>, in any case.</summary>
    LinkedUrl[] GetLinkedUrls(string? prefix = null, int skip = 0, int take = 100) => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>Every node some published version links to, whether or not it still exists.</summary>
    Guid[] GetLinkedNodeIds() => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>Whether links are indexed, and how much indexing is waiting. Anyone may ask.</summary>
    LinkIndexStatus GetLinkIndexStatus() => LinkIndexStatus.NotSupported;
    /// <summary>
    /// Queues the nodes of the types that can hold a link (the types given, each exactly; all when none are) to have
    /// their links read again, and answers how many. Nothing is queued while the link index is off.
    /// </summary>
    int ReIndexLinks(IEnumerable<Guid>? nodeTypeIds = null) => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>Empties the links every version holds, and so the link index. Answers how many versions held any.</summary>
    int ClearIndexedLinks() => throw new NotSupportedException("This store keeps no link index. ");
    /// <summary>
    /// What the store has been doing, cheaply enough to ask every few seconds - see
    /// <see cref="StoreCounters"/> for what the numbers count and what resets them.
    /// </summary>
    StoreCounters PeekCounters();

    /// <summary>Every memory budget of this database, with what it holds right now. See <see cref="MemoryBudget"/>.</summary>
    MemoryBudget[] GetMemoryBudgets();
    /// <summary>Changes one budget for as long as the database stays open; false when that component cannot be
    /// adjusted while running. Persisting the new value is the caller's business (it is a setting).</summary>
    bool TrySetMemoryBudget(MemoryBudgetKind kind, Guid engineId, long bytes);
    /// <summary>
    /// Queues text extraction and indexing for every node of a text indexed type, and returns how
    /// many were queued. The work itself runs as background tasks: nothing is deleted, each node's
    /// search text is extracted again and rewritten as its task runs. What this repairs is a text
    /// index that no longer matches the data - after index files were lost, after text indexing was
    /// turned on for more types or properties, or after a change of text index engine.
    /// </summary>
    int ReIndexAllText();
    /// <summary>
    /// Queues text indexing - and semantic indexing, where the type has it - for every node of the
    /// given types (each type exactly, not its descendants), and returns how many tasks were queued.
    /// What a change of what goes into a type's text needs: a property put into or left out of the text
    /// index, a boost, a display name, text indexing turned on. The nodes already stored keep the text
    /// they were indexed with until they are indexed again.
    /// </summary>
    int ReIndexText(IEnumerable<Guid> nodeTypeIds);
    /// <summary>
    /// Empties the indexed text of every node of the given types (each type exactly), and returns how
    /// many nodes - or published revisions - were cleared. What turning text indexing off for a type needs
    /// first, while the type is still text indexed: an index only takes out the text of a node whose type
    /// it indexes, so once the type is off the nodes would stay findable by text search until the indexes
    /// are rebuilt from scratch.
    /// </summary>
    int ClearIndexedText(IEnumerable<Guid> nodeTypeIds);
}

public static class IDataStoreExtensions {
    public static bool IsTaskQueueBusy(this IDataStore store) {
        if (store.State != DataStoreState.Open) throw new InvalidOperationException("DataStore is not open");
        if (store.TaskQueue.CountTasks(BatchState.Pending) > 0) return true;
        if (store.TaskQueue.CountTasks(BatchState.Running) > 0) return true;
        if (store.TaskQueuePersisted != null) {
            if (store.TaskQueuePersisted.CountTasks(BatchState.Pending) > 0) return true;
            if (store.TaskQueuePersisted.CountTasks(BatchState.Running) > 0) return true;
        }
        return false;
    }
    /// <summary>Queues a backup: a copy (or a truncated rewrite) of the log into the backup folder. The
    /// batch is queued under <paramref name="groupKey"/>, which is how a caller can follow it in the task queue.</summary>
    public static void BackUpNow(this IDataStore store, bool truncate, bool keepForever, IIOProvider? destination = null, string groupKey = "Backup") {
        if (destination == null) destination = store.IOBackup;
        var fileKey = FileKeyUtility.WAL_GetFileKeyForBackup(DateTime.UtcNow, keepForever);
        var task = new RewriteTask() {
            HotSwapToNewFile = false,
            DeleteOldDbFilesAfterHotSwap = false,
            NewLogFileKey = fileKey,
            IO = destination,
            Truncate = truncate,
            IsBackup = true,
        };
        store.EnqueueTask(task, groupKey);
    }
    public static void UpdateProperty(this IDataStore store, Guid nodeId, Guid propertyId, object value, bool? flushToDisk = null) {
        var transaction = new TransactionData();
        transaction.UpdateIfDifferentProperty(nodeId, propertyId, value);
        store.Execute(transaction, flushToDisk);
    }
}
