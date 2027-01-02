using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.FileConversion;
using Relatude.DB.IO;
using Relatude.DB.Query;
using Relatude.DB.Tasks;
using Relatude.DB.Transactions;
using Relatude.DB.Web;
using System.Diagnostics.CodeAnalysis;
using Relatude.DB.Query.Data;

namespace Relatude.DB.DataStores;

public class DataStoreSession : IDataStore {
    private readonly IDataStore _datastore;
    public DataStoreSession(QueryContext context, IDataStore datastore) {
        QueryContext = context;
        _datastore = datastore;
    }
    public QueryContext QueryContext { get; }

    public void SetDefaultQueryContext(QueryContext ctx) => _datastore.SetDefaultQueryContext(ctx);
    public IPasswordProtector? Passwords => _datastore.Passwords;
    public void Dispose() => _datastore.Dispose();
    public void LogInfo(string text, string? details = null, bool replace = false) => _datastore.LogInfo(text, details, replace);
    public void LogWarning(string text, string? details = null) => _datastore.LogWarning(text, details);
    public void LogError(string description, Exception error) => _datastore.LogError(description, error);
    public void Log(SystemLogEntryType type, string text, string? details = null, bool replace = false) => _datastore.Log(type, text, details, replace);
    public TraceEntry[] GetSystemTrace(int skip, int take) => _datastore.GetSystemTrace(skip, take);
    public DateTime GetLatestSystemTraceTimestamp() => _datastore.GetLatestSystemTraceTimestamp();

    public Datamodel Datamodel => _datastore.Datamodel;
    public DataStoreState State => _datastore.State;
    public DataStoreStatus GetStatus() => _datastore.GetStatus();
    public DataStoreOpeningStatus GetOpeningStatus() => _datastore.GetOpeningStatus();

    public long RegisterActvity(DataStoreActivityCategory category, string? description = null, int? percentageProgress = null)
        => _datastore.RegisterActvity(category, description, percentageProgress);
    public long RegisterChildActvity(long parentId, DataStoreActivityCategory category, string? description = null, int? percentageProgress = null)
        => _datastore.RegisterChildActvity(parentId, category, description, percentageProgress);
    public void UpdateActivity(long activityId, string? description = null, int? percentageProgress = null)
        => _datastore.UpdateActivity(activityId, description, percentageProgress);
    public void UpdateActivityProgress(long activityId, int? percentageProgress = null)
        => _datastore.UpdateActivityProgress(activityId, percentageProgress);
    public void DeRegisterActivity(long activityId)
        => _datastore.DeRegisterActivity(activityId);

    public Task<Guid> InitiateMultipartUploadAsync(PropertyPath propertyPath, string fileName, QueryContext? ctx = null) => _datastore.InitiateMultipartUploadAsync(propertyPath, fileName, ctx ?? QueryContext);
    public Task AppendMultipartUploadAsync(Guid fileId, byte[] data, int length) => _datastore.AppendMultipartUploadAsync(fileId, data, length);
    public Task<FileValue> FinalizeMultipartUploadAsync(Guid fileId, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) => _datastore.FinalizeMultipartUploadAsync(fileId, maxWaitForMetaUpdate, ctx ?? QueryContext);
    public Task CancelMultipartUpload(Guid fileId) => _datastore.CancelMultipartUpload(fileId);
    public bool FileStoreSupportsMultipartUploads(PropertyPath propertyPath) => _datastore.FileStoreSupportsMultipartUploads(propertyPath);

    public AIEngine AI => _datastore.AI;
    public bool HasAIEngine => _datastore.HasAIEngine;
    public IStoreLogger Logger => _datastore.Logger;

    public TaskQueue TaskQueue => _datastore.TaskQueue;
    public TaskQueue? TaskQueuePersisted => _datastore.TaskQueuePersisted;
    public int TaskQueueThrottle { get => _datastore.TaskQueueThrottle; set => _datastore.TaskQueueThrottle = value; }
    public void EnqueueTask(TaskData task, string? groupKey = null) => _datastore.EnqueueTask(task, groupKey);
    public void RegisterRunner(ITaskRunner runner) => _datastore.RegisterRunner(runner);
    public Jobs Jobs => _datastore.Jobs;

    // Access controlled changes
    public Task<TransactionResult> ExecuteAsync(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null)
        => _datastore.ExecuteAsync(transaction, flushToDisk, ctx ?? QueryContext);
    public TransactionResult Execute(TransactionData transaction, bool? flushToDisk = null, QueryContext? ctx = null)
        => _datastore.Execute(transaction, flushToDisk, ctx ?? QueryContext);


    // Revisions:
    public NodeDataRevision[] GetRevisions(Guid nodeId, QueryContext? ctx = null)
        => _datastore.GetRevisions(nodeId, ctx ?? QueryContext);

    // Node versions from the transaction log:
    public NodeVersionData[] FindOlderVersions(Guid nodeId, int maxCount = 100, QueryContext? ctx = null)
        => _datastore.FindOlderVersions(nodeId, maxCount, ctx ?? QueryContext);
    public LogHistoryStatus GetLogHistoryStatus() => _datastore.GetLogHistoryStatus();
    public SearchWordsState GetSearchWords() => _datastore.GetSearchWords();
    public SearchWordsState SetSearchWords(SearchWords words) => _datastore.SetSearchWords(words);
    public void RebuildWordIndexes(Action<double>? progress = null) => _datastore.RebuildWordIndexes(progress);
    public void StartBasicCountMetric() => _datastore.StartBasicCountMetric();
    public BasicCountMetric EndBasicCountMetric() => _datastore.EndBasicCountMetric();
    public LogChangePage ReadLogChanges(LogChangeQuery query, QueryContext? ctx = null) => _datastore.ReadLogChanges(query, ctx ?? QueryContext);
    public LogActivity AnalyseLogChanges(LogActivityQuery query, QueryContext? ctx = null) => _datastore.AnalyseLogChanges(query, ctx ?? QueryContext);
    public NodeVersionData? FindVersionAt(Guid nodeId, long timestamp, QueryContext? ctx = null, Guid? revisionId = null) => _datastore.FindVersionAt(nodeId, timestamp, ctx ?? QueryContext, revisionId);
    public void RebuildLogHistory(QueryContext? ctx = null) => _datastore.RebuildLogHistory(ctx ?? QueryContext);

    // Access controlled queries
    public object? Query(string query, IEnumerable<Parameter> parameters, QueryContext? userCtx = null)
        => _datastore.Query(query, parameters, userCtx ?? QueryContext);
    public Task<object?> QueryAsync(string query, IEnumerable<Parameter> parameters, QueryContext? userCtx = null)
        => _datastore.QueryAsync(query, parameters, userCtx ?? QueryContext);

    public Task<INodeDataExternal> GetAsync(Guid id, QueryContext? ctx = null) => _datastore.GetAsync(id, ctx ?? QueryContext);
    public Task<IEnumerable<INodeDataExternal>> GetAsync(IEnumerable<int> __ids, QueryContext? ctx = null)
        => _datastore.GetAsync(__ids, ctx ?? QueryContext);
    public Task<INodeDataExternal> GetAsync(int id, QueryContext? ctx = null)
        => _datastore.GetAsync(id, ctx ?? QueryContext);
    public INodeData Get(Guid id, QueryContext? ctx = null)
        => _datastore.Get(id, ctx ?? QueryContext);
    public INodeData Get(int id, QueryContext? ctx = null)
        => _datastore.Get(id, ctx ?? QueryContext);
    public INodeData Get(NodeKey id, QueryContext? ctx = null)
        => _datastore.Get(id, ctx ?? QueryContext);
    public bool TryGet(Guid id, [MaybeNullWhen(false)] out INodeDataExternal nodeData, QueryContext? ctx = null)
        => _datastore.TryGet(id, out nodeData, ctx ?? QueryContext);
    public bool TryGet(int id, [MaybeNullWhen(false)] out INodeDataExternal nodeData, QueryContext? ctx = null)
        => _datastore.TryGet(id, out nodeData, ctx ?? QueryContext);
    public bool TryGetGuid(int id, out Guid guid, QueryContext? ctx = null)
        => _datastore.TryGetGuid(id, out guid, ctx ?? QueryContext);
    public IEnumerable<INodeData> Get(IEnumerable<int> __ids, QueryContext? ctx = null)
        => _datastore.Get(__ids, ctx ?? QueryContext);
    public IEnumerable<INodeData> Get(IEnumerable<Guid> __ids, QueryContext? ctx = null)
        => _datastore.Get(__ids, ctx ?? QueryContext);

    public bool TryGetValue<T>(PropertyPath path, [MaybeNullWhen(false)] out T value, QueryContext? ctx = null) => _datastore.TryGetValue(path, out value, ctx ?? QueryContext);
    public T GetValue<T>(PropertyPath path, QueryContext? ctx = null) => _datastore.GetValue<T>(path, ctx ?? QueryContext);

    public Task<FileValue> FileUploadAsync(PropertyPath target, IIOProvider source, string[] fileKey, string? fileName = null, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null)
        => _datastore.FileUploadAsync(target, source, fileKey, fileName, maxWaitForMetaUpdate, ctx ?? QueryContext);
    public Task<FileValue> FileUploadAsync(PropertyPath target, Stream source, string fileName, int? maxWaitForMetaUpdate, QueryContext? ctx = null)
        => _datastore.FileUploadAsync(target, source, fileName, maxWaitForMetaUpdate, ctx ?? QueryContext);
    public Task FileDeleteAsync(PropertyPath target, QueryContext? ctx = null) => _datastore.FileDeleteAsync(target, ctx ?? QueryContext);
    public Task<FileValue> FileDownloadAsync(PropertyPath target, Stream outStream, QueryContext? ctx = null) => _datastore.FileDownloadAsync(target, outStream, ctx ?? QueryContext);
    public Task<FileValue?[]> FileCopyAsync(IReadOnlyList<(PropertyPath From, PropertyPath To)> files, QueryContext? ctx = null) => _datastore.FileCopyAsync(files, ctx ?? QueryContext);
    public Task<FileUploadResult[]> FileUploadManyAsync(IReadOnlyList<FileUpload> files, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null)
        => _datastore.FileUploadManyAsync(files, maxWaitForMetaUpdate, ctx ?? QueryContext);
    public Task<Stream> GetFileStream(FileValue value) => _datastore.GetFileStream(value);
    public bool TryGetLocalFilePath(FileValue value, [MaybeNullWhen(false)] out string path) => _datastore.TryGetLocalFilePath(value, out path);
    public RelationPlaces GetRelationPlaces(Guid nodeTypeId, Guid propertyId, Guid siteId = default, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null)
        => _datastore.GetRelationPlaces(nodeTypeId, propertyId, siteId, max, from, ctx ?? QueryContext, rules);
    public RelationFit[] FitsRelationRules(Guid nodeTypeId, Guid propertyId, IReadOnlyList<Guid> others, Guid nodeId = default, Guid siteId = default, bool leads = false, QueryContext? ctx = null, RelationRules? rules = null)
        => _datastore.FitsRelationRules(nodeTypeId, propertyId, others, nodeId, siteId, leads, ctx ?? QueryContext, rules);
    public RelationsOutside GetRelationsOutsideRules(Guid nodeTypeId, Guid propertyId, int max = 100, int from = 0, QueryContext? ctx = null, RelationRules? rules = null)
        => _datastore.GetRelationsOutsideRules(nodeTypeId, propertyId, max, from, ctx ?? QueryContext, rules);
    public RelationLimitBreak[] GetRelationLimitBreaks(Guid relationId, int maxCountTo, int maxCountFrom, bool disallowCircularReferences)
        => _datastore.GetRelationLimitBreaks(relationId, maxCountTo, maxCountFrom, disallowCircularReferences);
    public NodeWriteRights? GetWriteRights(Guid nodeId, QueryContext? ctx = null) => _datastore.GetWriteRights(nodeId, ctx ?? QueryContext);
    public TypeWriteRights? GetTypeWriteRights(Guid nodeTypeId, QueryContext? ctx = null) => _datastore.GetTypeWriteRights(nodeTypeId, ctx ?? QueryContext);
    public TypeWriteRights? GetTypeWriteRights(Guid nodeTypeId, Guid collectionId, QueryContext? ctx = null) => _datastore.GetTypeWriteRights(nodeTypeId, collectionId, ctx ?? QueryContext);
    public Guid[] GetCultureFallbackOrder(Guid collectionId = default) => _datastore.GetCultureFallbackOrder(collectionId);
    public SingleVersions? GetSingleVersions(IReadOnlyList<Guid> nodeIds, QueryContext? ctx = null) => _datastore.GetSingleVersions(nodeIds, ctx ?? QueryContext);
    public IndexedValues? GetIndexedValues(Guid propertyId, int[] ids, QueryContext? ctx = null) => _datastore.GetIndexedValues(propertyId, ids, ctx ?? QueryContext);
    public Task<bool> FileExistsAsync(FileValue value) => _datastore.FileExistsAsync(value);
    public Task<bool> IsFileUploadedAndAvailableAsync(PropertyPath target, QueryContext? ctx = null) => _datastore.IsFileUploadedAndAvailableAsync(target, ctx ?? QueryContext);
    public FileValue? UpdateFileMetaIfNotSet(PropertyPath propertyPath, Guid fileId, BasicFileMeta meta, QueryContext? ctx = null) => _datastore.UpdateFileMetaIfNotSet(propertyPath, fileId, meta, ctx ?? QueryContext);
    public void UseFileAnalysisProviders(Relatude.DB.Imaging.IImagingProvider? imaging, Relatude.DB.FileToText.IFileToTextProvider? fileToText) => _datastore.UseFileAnalysisProviders(imaging, fileToText);
    public void UseTranscriptTranslation(Relatude.DB.Translation.ITranslationProvider? translation) => _datastore.UseTranscriptTranslation(translation);
    public void UseVoiceOver(Relatude.DB.Voice.IVoiceProvider? voice) => _datastore.UseVoiceOver(voice);
    public void ClearFailedConversion(PropertyPath propertyPath, FileAdjustmentBase adj, QueryContext? ctx = null) => _datastore.ClearFailedConversion(propertyPath, adj, ctx ?? QueryContext);
    public int QueueMissingFileAnalyses(IEnumerable<Guid>? nodeTypeIds = null) => _datastore.QueueMissingFileAnalyses(nodeTypeIds);
    public FileAnalysisState GetFileAnalyses(PropertyPath propertyPath, FileValue value) => _datastore.GetFileAnalyses(propertyPath, value);
    public Task<FileAnalysisReport> AnalyseFileAsync(PropertyPath propertyPath, FileAnalysisKinds kinds, bool force = false, QueryContext? ctx = null, CancellationToken cancellationToken = default)
        => _datastore.AnalyseFileAsync(propertyPath, kinds, force, ctx ?? QueryContext, cancellationToken);
    public Task<FileAnalysisReport> AnalyseFileAsync(PropertyPath propertyPath, FileAnalysisKinds kinds, bool force, QueryContext? ctx, IProgress<FileAnalysisProgress>? progress, CancellationToken cancellationToken = default)
        => _datastore.AnalyseFileAsync(propertyPath, kinds, force, ctx ?? QueryContext, progress, cancellationToken);

    public bool TryGetNodeType(Guid id, out Guid nodeTypeId)
        => _datastore.TryGetNodeType(id, out nodeTypeId);
    public Guid GetNodeType(Guid id) => _datastore.GetNodeType(id);
    public Guid GetNodeType(int id) => _datastore.GetNodeType(id);
    public Guid GetNodeType(NodeKey id) => _datastore.GetNodeType(id);
    public Dictionary<NodeKey, Guid> GetNodeType(IEnumerable<NodeKey> ids) => _datastore.GetNodeType(ids);

    public bool Exists(int id, QueryContext? ctx = null) => _datastore.Exists(id, ctx ?? QueryContext);
    public bool Exists(Guid id, QueryContext? ctx = null) => _datastore.Exists(id, ctx ?? QueryContext);
    public bool ExistsAndIsType(Guid id, Guid nodeTypeId, QueryContext? ctx = null) => _datastore.ExistsAndIsType(id, nodeTypeId, ctx ?? QueryContext);
    public bool ContainsRelation(Guid relationId, Guid from, Guid to, bool fromTargetToSource, QueryContext? ctx = null) {
        return _datastore.ContainsRelation(relationId, from, to, fromTargetToSource, ctx ?? QueryContext);
    }
    public INodeData[] GetRelatedNodesFromPropertyId(Guid propertyId, Guid from, QueryContext? ctx = null)
        => _datastore.GetRelatedNodesFromPropertyId(propertyId, from, ctx ?? QueryContext);
    public bool TryGetRelatedNodeFromPropertyId(Guid propertyId, Guid from, [MaybeNullWhen(false)] out INodeDataExternal node, QueryContext? ctx = null)
        => _datastore.TryGetRelatedNodeFromPropertyId(propertyId, from, out node, ctx ?? QueryContext);
    public int GetRelatedCountFromPropertyId(Guid propertyId, Guid from, QueryContext? ctx = null)
        => _datastore.GetRelatedCountFromPropertyId(propertyId, from, ctx ?? QueryContext);
    public IEnumerable<Guid> GetRelatedNodeIdsFromRelationId(Guid relationId, Guid from, bool fromTargetToSource, QueryContext? ctx = null)
        => _datastore.GetRelatedNodeIdsFromRelationId(relationId, from, fromTargetToSource, ctx ?? QueryContext);
    public IEnumerable<Guid> GetAllRelatedNodeIdsFromRelationId(Guid relationId, Guid from, bool fromTargetToSource)
        => _datastore.GetAllRelatedNodeIdsFromRelationId(relationId, from, fromTargetToSource);

    public long GetLastTimestampID() => _datastore.GetLastTimestampID();
    public long PeekLastTimestamp() => _datastore.PeekLastTimestamp();
    public Task MaintenanceAsync(MaintenanceAction actions) => _datastore.MaintenanceAsync(actions);
    public void Maintenance(MaintenanceAction actions) => _datastore.Maintenance(actions);
    public void ClearNodeCache() => _datastore.ClearNodeCache();
    public void SaveIndexStates(bool forceRefresh = false, bool nodeSegmentsOnly = false)
        => _datastore.SaveIndexStates(forceRefresh, nodeSegmentsOnly);
    public DataStoreInfo GetInfo() => _datastore.GetInfo();
    public Task<DataStoreInfo> GetInfoAsync() => _datastore.GetInfoAsync();
    public void Open(bool ThrowOnBadLogFile = false, bool ignoreStateFileLoadExceptions = true)
        => _datastore.Open(ThrowOnBadLogFile, ignoreStateFileLoadExceptions);
    public void Close() => _datastore.Close();

    public void RefreshLock(Guid lockId) => _datastore.RefreshLock(lockId);

    public Task<Guid> RequestGlobalLockAsync(double lockDurationInMs, double maxWaitTimeInMs)
        => _datastore.RequestGlobalLockAsync(lockDurationInMs, maxWaitTimeInMs);
    public Task<Guid> RequestLockAsync(Guid nodeId, double lockDurationInMs, double maxWaitTimeInMs)
        => _datastore.RequestLockAsync(nodeId, lockDurationInMs, maxWaitTimeInMs);
    public Task<Guid> RequestLockAsync(int nodeId, double lockDurationInMs, double maxWaitTimeInMs)
        => _datastore.RequestLockAsync(nodeId, lockDurationInMs, maxWaitTimeInMs);
    public void ReleaseLock(Guid lockId) => _datastore.ReleaseLock(lockId);

    public IIOProvider IO => _datastore.IO;
    public IIOProvider IOIndex => _datastore.IOIndex;
    public IIOProvider IOBackup => _datastore.IOBackup;

    public void RewriteStore(bool hotSwapToNewFile, string[] newLogFileKey, IIOProvider? destinationIO = null)
        => _datastore.RewriteStore(hotSwapToNewFile, newLogFileKey, destinationIO);
    public string? CancelRunningRewriteIfAny() => _datastore.CancelRunningRewriteIfAny();
    public void CopyStore(string[] newLogFileKey, IIOProvider? destinationIO = null)
        => _datastore.CopyStore(newLogFileKey, destinationIO);
    public void RewriteStore(bool hotSwapToNewFile, string[] newLogFileKey, IIOProvider? destinationIO, LogCopyEncryption? encryption)
        => _datastore.RewriteStore(hotSwapToNewFile, newLogFileKey, destinationIO, encryption);
    public void CopyStore(string[] newLogFileKey, IIOProvider? destinationIO, LogCopyEncryption? encryption)
        => _datastore.CopyStore(newLogFileKey, destinationIO, encryption);
    public int DeleteOldLogs() => _datastore.DeleteOldLogs();
    public void SetTimestamp(long timestamp) => _datastore.SetTimestamp(timestamp);
    public long Timestamp => _datastore.Timestamp;
    public RevertWindowInfo? RevertWindow => _datastore.RevertWindow;
    public long BeginRevertWindow(bool saveStateFirst = true) => _datastore.BeginRevertWindow(saveStateFirst);
    public void CommitRevertWindow() => _datastore.CommitRevertWindow();
    public DeleteTransactionsResult RollbackRevertWindow() => _datastore.RollbackRevertWindow();
    public DeleteTransactionsResult DeleteTransactionsAfter(long afterTimestamp, bool dryRun = false) => _datastore.DeleteTransactionsAfter(afterTimestamp, dryRun);

    public TextExtract[] GetTextExtract(IEnumerable<int> ids, TextIndexType indexType)
        => _datastore.GetTextExtract(ids, indexType);
    public bool IsOwnUrl(string url) => _datastore.IsOwnUrl(url);
    public NodeLink[] GetLinksFrom(Guid nodeId, QueryContext? ctx = null, Guid? revisionId = null) => _datastore.GetLinksFrom(nodeId, ctx ?? QueryContext, revisionId);
    public Guid[] GetMirrorHosts(Guid nodeId, QueryContext? ctx = null) => _datastore.GetMirrorHosts(nodeId, ctx ?? QueryContext);
    public NodePath[] GetMirrors(Guid nodeId, QueryContext? ctx = null) => _datastore.GetMirrors(nodeId, ctx ?? QueryContext);
    public Guid[] GetLinkSources(Guid targetNodeId, QueryContext? ctx = null) => _datastore.GetLinkSources(targetNodeId, ctx ?? QueryContext);
    public Guid[] GetLinkSources(string url, QueryContext? ctx = null) => _datastore.GetLinkSources(url, ctx ?? QueryContext);
    public LinkedUrl[] GetLinkedUrls(string? prefix = null, int skip = 0, int take = 100) => _datastore.GetLinkedUrls(prefix, skip, take);
    public Guid[] GetLinkedNodeIds() => _datastore.GetLinkedNodeIds();
    public LinkIndexStatus GetLinkIndexStatus() => _datastore.GetLinkIndexStatus();
    public int ReIndexLinks(IEnumerable<Guid>? nodeTypeIds = null) => _datastore.ReIndexLinks(nodeTypeIds);
    public int ClearIndexedLinks() => _datastore.ClearIndexedLinks();
    public int ReIndexAllText() => _datastore.ReIndexAllText();
    public int ReIndexText(IEnumerable<Guid> nodeTypeIds) => _datastore.ReIndexText(nodeTypeIds);
    public int ClearIndexedText(IEnumerable<Guid> nodeTypeIds) => _datastore.ClearIndexedText(nodeTypeIds);
    public StoreCounters PeekCounters() => _datastore.PeekCounters();
    public MemoryBudget[] GetMemoryBudgets() => _datastore.GetMemoryBudgets();
    public bool TrySetMemoryBudget(MemoryBudgetKind kind, Guid engineId, long bytes) => _datastore.TrySetMemoryBudget(kind, engineId, bytes);

    public int GetId(Guid guid) => _datastore.GetId(guid);
    public Guid GetGuid(int id) => _datastore.GetGuid(id);

    INodeDataExternal IDataStore.Get(Guid id, QueryContext? ctx) => _datastore.Get(id, ctx ?? QueryContext);

    INodeDataExternal IDataStore.Get(int id, QueryContext? ctx) => _datastore.Get(id, ctx ?? QueryContext);
    INodeDataExternal IDataStore.Get(NodeKey id, QueryContext? ctx) => _datastore.Get(id, ctx ?? QueryContext);
    IEnumerable<INodeDataExternal> IDataStore.Get(IEnumerable<int> __ids, QueryContext? ctx) => _datastore.Get(__ids, ctx ?? QueryContext);
    IEnumerable<INodeDataExternal> IDataStore.Get(IEnumerable<Guid> __ids, QueryContext? ctx) => _datastore.Get(__ids, ctx ?? QueryContext);
    INodeDataExternal[] IDataStore.GetRelatedNodesFromPropertyId(Guid propertyId, Guid from, QueryContext? ctx) => _datastore.GetRelatedNodesFromPropertyId(propertyId, from, ctx ?? QueryContext);

    public bool TryGetNodeMeta(Guid id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null) => _datastore.TryGetNodeMeta(id, out meta, ctx ?? QueryContext);
    public bool TryGetNodeMeta(int id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null) => _datastore.TryGetNodeMeta(id, out meta, ctx ?? QueryContext);
    public bool TryGetNodeMeta(NodeKey id, [MaybeNullWhen(false)] out NodeMeta meta, QueryContext? ctx = null) => _datastore.TryGetNodeMeta(id, out meta, ctx ?? QueryContext);


    public bool TryGetAddress(Guid id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null) => _datastore.TryGetAddress(id, out meta, ctx ?? QueryContext);
    public bool TryGetAddress(int id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null) => _datastore.TryGetAddress(id, out meta, ctx ?? QueryContext);
    public bool TryGetAddress(NodeKey id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null) => _datastore.TryGetAddress(id, out meta, ctx ?? QueryContext);

    public bool TryGetNodeIdFromAddress(string address, out Guid nodeId) => _datastore.TryGetNodeIdFromAddress(address, out nodeId);
    public bool TryGetNodeIdFromAddress(string address, out Guid nodeId, out string? cultureCode) => _datastore.TryGetNodeIdFromAddress(address, out nodeId, out cultureCode);
    public bool TryGetNodeIdFromAddress(string address, out int nodeId) => _datastore.TryGetNodeIdFromAddress(address, out nodeId);
    public bool TryGetNodeIdFromAddress(string address, out int nodeId, out string? cultureCode) => _datastore.TryGetNodeIdFromAddress(address, out nodeId, out cultureCode);
    public bool TryGetNodeDataFromAddress(string address, [MaybeNullWhen(false)] out INodeDataExternal nodeData) => _datastore.TryGetNodeDataFromAddress(address, out nodeData);
    public NodeKeyWithCulture[] GetNodeIdsFromAddress(string address) => _datastore.GetNodeIdsFromAddress(address);
    public bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address) => _datastore.WillAddressResultInUniqueUrl(node, cultureId, address);
    public bool IsUrlParentRelation(Guid relationId, out bool parentIsSource) => _datastore.IsUrlParentRelation(relationId, out parentIsSource);
    public string ExternalizeContentLinks(string content, QueryContext? ctx = null) => _datastore.ExternalizeContentLinks(content, ctx ?? QueryContext);
    public string InternalizeContentLinks(string content, QueryContext? ctx = null) => _datastore.InternalizeContentLinks(content, ctx ?? QueryContext);
    public string GetContentLink(NodePath node) => _datastore.GetContentLink(node);
    public string GetContentLink(PropertyPath property, FileAdjustmentBase? adjustment = null) => _datastore.GetContentLink(property, adjustment);
    public bool TryParseContentLink(string link, [MaybeNullWhen(false)] out UrlKeys result) => _datastore.TryParseContentLink(link, out result);

    public bool CanConvert(FileFormat from, FileFormat to) => _datastore.CanConvert(from, to);
    public bool CanConvert(PropertyPath propertyPath, FileAdjustmentBase adj, QueryContext? ctx = null) => _datastore.CanConvert(propertyPath, adj, ctx ?? QueryContext);
    public bool CanCountWords(Guid propertyId, QueryContext? ctx = null) => _datastore.CanCountWords(propertyId, ctx ?? QueryContext);
    public TimeSpan EstimateWordCountDuration(Guid propertyId, WordCountOptions options, QueryContext? ctx = null) => _datastore.EstimateWordCountDuration(propertyId, options, ctx ?? QueryContext);

    public string GetUrl(NodeKey nodeKey, bool absolute = false, QueryContext? ctx = null) => _datastore.GetUrl(nodeKey, absolute, ctx ?? QueryContext);
    public string GetUrl(NodePath nodePath, bool absolute = false, QueryContext? ctx = null) => _datastore.GetUrl(nodePath, absolute, ctx ?? QueryContext);
    public string GetUrl(PropertyPath propertyPath, bool absolute, QueryContext? ctx = null) => _datastore.GetUrl(propertyPath, absolute, ctx ?? QueryContext);
    public string GetUrl(PropertyPath propertyPath, FileAdjustmentBase adj, bool absolute, QueryContext? ctx = null) => _datastore.GetUrl(propertyPath, adj, absolute, ctx ?? QueryContext);

    public bool TryParseUrl(string url, [MaybeNullWhen(false)] out UrlKeys parseResult, QueryContext? ctx = null) => _datastore.TryParseUrl(url, out parseResult, ctx ?? QueryContext);
    public bool TryParseUrlForContent(string url, [MaybeNullWhen(false)] out UrlContent parseResultContent, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false) => _datastore.TryParseUrlForContent(url, out parseResultContent, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<UrlContent> GetUrlContentAsync(UrlKeys keys, int maxWaitMs = -1, QueryContext? ctx = null, bool firstInQueue = false) => _datastore.GetUrlContentAsync(keys, maxWaitMs, ctx ?? QueryContext, firstInQueue);


    public Task<Stream> GetFileStream(string url, int maxWait, QueryContext? ctx = null, bool firstInQueue = false) => _datastore.GetFileStream(url, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<StateAndStream> GetFileStreamAndState(string url, int maxWait, QueryContext? ctx = null, bool firstInQueue = false) => _datastore.GetFileStreamAndState(url, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<Stream> GetFileStream(PropertyPath propertyPath, QueryContext? ctx = null) => _datastore.GetFileStream(propertyPath, ctx ?? QueryContext);
    public Task<Stream> GetFileStream(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.GetFileStream(propertyPath, adj, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<StateAndStream> GetFileStreamAndState(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.GetFileStreamAndState(propertyPath, adj, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<StateAndStream> GetFileStreamAndStateForUrl(PropertyPath propertyPath, FileAdjustmentBase adj, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.GetFileStreamAndStateForUrl(propertyPath, adj, maxWait, ctx ?? QueryContext, firstInQueue);
    public Task<StreamAndValue> GetFileStreamAndValue(PropertyPath propertyPath, QueryContext? ctx = null)
        => _datastore.GetFileStreamAndValue(propertyPath, ctx ?? QueryContext);
    public bool TryGetConversionInfo(PropertyPath propertyPath, FileAdjustmentBase adj, bool requestIfNot, [MaybeNullWhen(false)] out FileConversionProgressInfo progressInfo, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.TryGetConversionInfo(propertyPath, adj, requestIfNot, out progressInfo, ctx ?? QueryContext, firstInQueue);
    public bool IsFileReady(PropertyPath propertyPath, FileAdjustmentBase adj, bool requestIfNot, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.IsFileReady(propertyPath, adj, requestIfNot, ctx ?? QueryContext, firstInQueue);
    public void EnsureConversionRequested(PropertyPath propertyPath, FileAdjustmentBase adj, QueryContext? ctx = null, bool firstInQueue = false)
        => _datastore.EnsureConversionRequested(propertyPath, adj, ctx ?? QueryContext, firstInQueue);

    public FileConversions GetConversions(QueryContext? ctx = null) => _datastore.GetConversions(ctx ?? QueryContext);
    public Task CancelAllConversions(bool permanently, QueryContext? ctx = null) => _datastore.CancelAllConversions(permanently, ctx ?? QueryContext);
    public Task CancelConversion(Guid conversionId, bool permanently, QueryContext? ctx = null) => _datastore.CancelConversion(conversionId, permanently, ctx ?? QueryContext);
    public void ClearAllCachedConversions(QueryContext? ctx = null) => _datastore.ClearAllCachedConversions(ctx ?? QueryContext);
    public void ClearAllCachedConversionsErrors(QueryContext? ctx = null) => _datastore.ClearAllCachedConversionsErrors(ctx ?? QueryContext);



}
