using System.Runtime.CompilerServices;
﻿using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Files;
using Relatude.DB.DataStores.History;
using Relatude.DB.DataStores.Stores;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.FileConversion;
using Relatude.DB.IO;
using Relatude.DB.Serialization;
using Relatude.DB.Transactions;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    /// <summary>The store a file value's bytes are in, by the store id the value records. Guid.Empty is
    /// the implicit store, also once a configured store has become the default.</summary>
    internal IFileStore getFileStore(Guid fileStoreId) {
        IFileStore fileStore;
        if (fileStoreId == Guid.Empty) {
            fileStore = _implicitFileStore;
        } else {
            if (!_fileStores.TryGetValue(fileStoreId, out fileStore!)) throw new Exception("File store not found");
        }
        return fileStore;
    }
    /// <summary>
    /// Changes how an open MultiFile store writes new files - its hash, and whether it keeps one copy per
    /// content - without reopening the database; what a changed setting otherwise does at the next open.
    /// False for a store that has no such choice: a SingleFile one, and the implicit store, which has no
    /// settings to keep the change in - it would be back to MD5 and one copy per upload at the next open.
    /// Files already stored are read as before.
    /// </summary>
    public bool SetFileStoreWriteOptions(Guid fileStoreId, bool sameHashSameFile, FileHashAlgorithm hashAlgorithm) {
        if (fileStoreId == Guid.Empty || getFileStore(fileStoreId) is not MultiFileStore multi) return false;
        multi.SetWriteOptions(sameHashSameFile, hashAlgorithm);
        return true;
    }
    /// <summary>The store an upload into a file property goes to: the one the property names, or the
    /// default store when it names none (Guid.Empty).</summary>
    IFileStore getFileStoreOfProperty(Guid fileStorageProviderId) {
        return fileStorageProviderId == Guid.Empty ? _defaultFileStore : getFileStore(fileStorageProviderId);
    }
    async Task<FileValue> updateMetaIfRelevant(FileValue fileValue, int? maxWaitForMetaUpdate, QueryContext ctx) {
        if (fileValue.PropertyPath == null) return fileValue;
        // analysed in the background, in the revision the upload went into (a draft's file in the draft)
        queueFileAnalysisIfMissing(fileValue, revisionIdOf(fileValue.PropertyPath, ctx));
        if (maxWaitForMetaUpdate == null) {
            if (fileValue.FileType == FileType.Image) {
                maxWaitForMetaUpdate = 500;
            } else {
                maxWaitForMetaUpdate = 0;
            }
        }
        if (maxWaitForMetaUpdate.Value > 0) {
            var newFileValue = await updateFileMeta(fileValue.PropertyPath, fileValue.FileId, maxWaitForMetaUpdate.Value, ctx);
            if (newFileValue != null) fileValue = newFileValue;
        } else {
            enqueueUpdateFileMeta(fileValue.PropertyPath, fileValue.FileId, ctx);
        }
        return fileValue;
    }
    public async Task<FileValue> FileUploadAsync(PropertyPath propertyPath, IIOProvider source, string[] sourceFileKey, string? fileName = null, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        if (!Datamodel.Properties.TryGetValue(propertyPath.PropertyId, out var prop)) throw new Exception("Property not found");
        if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
        var fileProp = (FilePropertyModel)prop;
        ensureMayWriteFile(propertyPath, ctx);
        var fileStore = getFileStoreOfProperty(fileProp.FileStorageProviderId);
        var newFileId = Guid.NewGuid();
        using var inputStream = source.OpenRead(sourceFileKey, 0);
        fileName ??= sourceFileKey.FileName();
        var r = await fileStore.InsertAsync(newFileId, inputStream, fileName);
        var fileValue = FileValue.CreateNew(fileName, r.Length, r.FileHash, fileStore.Id, r.FileId, r.StoreKey, propertyPath);
        var t = new TransactionData();
        t.ForceUpdateProperty(propertyPath, fileValue);
        Execute(t, false, false, ctx);
        return await updateMetaIfRelevant(fileValue, maxWaitForMetaUpdate, ctx);
    }
    public async Task<FileValue> FileUploadAsync(PropertyPath propertyPath, Stream source, string fileName, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        if (!Datamodel.Properties.TryGetValue(propertyPath.PropertyId, out var prop)) throw new Exception("Property not found");
        if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
        var fileProp = (FilePropertyModel)prop;
        ensureMayWriteFile(propertyPath, ctx);
        var fileStore = getFileStoreOfProperty(fileProp.FileStorageProviderId);
        var newFileId = Guid.NewGuid();
        var r = await fileStore.InsertAsync(newFileId, source, fileName);
        var fileValue = FileValue.CreateNew(fileName, r.Length, r.FileHash, fileStore.Id, r.FileId, r.StoreKey, propertyPath);
        var t = new TransactionData();
        t.ForceUpdateProperty(propertyPath, fileValue);
        Execute(t, false, false, ctx);
        return await updateMetaIfRelevant(fileValue, maxWaitForMetaUpdate, ctx);
    }
    public async Task<FileUploadResult[]> FileUploadManyAsync(IReadOnlyList<FileUpload> files, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        var results = new FileUploadResult?[files.Count];
        // each file checked and its bytes stored first; one refused is answered and leaves the others
        var stored = new List<(int Index, FileValue Value)>();
        for (var i = 0; i < files.Count; i++) {
            var file = files[i];
            try {
                if (!Datamodel.Properties.TryGetValue(file.Target.PropertyId, out var prop)) throw new Exception("Property not found");
                if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
                ensureMayWriteFile(file.Target, ctx);
                var fileStore = getFileStoreOfProperty(((FilePropertyModel)prop).FileStorageProviderId);
                var r = await fileStore.InsertAsync(Guid.NewGuid(), file.Source, file.FileName);
                stored.Add((i, FileValue.CreateNew(file.FileName, r.Length, r.FileHash, fileStore.Id, r.FileId, r.StoreKey, file.Target)));
            } catch (Exception error) when (error is not OperationCanceledException) {
                results[i] = new(null, error);
            }
        }
        // then put in, all in one transaction; refused, one a transaction, so a node refused leaves the others in
        if (stored.Count > 0) {
            var t = new TransactionData();
            foreach (var (_, value) in stored) t.ForceUpdateProperty(value.PropertyPath!, value);
            try {
                Execute(t, false, false, ctx);
            } catch (Exception error) when (error is not OperationCanceledException) {
                if (stored.Count == 1) {
                    results[stored[0].Index] = new(null, error);
                } else {
                    foreach (var (index, value) in stored) {
                        try {
                            var one = new TransactionData();
                            one.ForceUpdateProperty(value.PropertyPath!, value);
                            Execute(one, false, false, ctx);
                        } catch (Exception refused) when (refused is not OperationCanceledException) {
                            results[index] = new(null, refused);
                        }
                    }
                }
            }
            foreach (var (index, value) in stored) {
                if (results[index] == null) results[index] = new(await updateMetaIfRelevant(value, maxWaitForMetaUpdate, ctx), null);
            }
        }
        return results.Select(r => r!).ToArray();
    }
    public async Task<FileValue?[]> FileCopyAsync(IReadOnlyList<(PropertyPath From, PropertyPath To)> files, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        foreach (var (_, to) in files) ensureMayWriteFile(to, ctx);
        var t = new TransactionData();
        var copies = files.Select(f => t.CopyFile(f.From, f.To)).ToArray();
        await resolveFileCopiesAsync(t, ctx); // here, so the bytes are read and written without blocking a thread
        Execute(t, flushToDisk: false, ctx);
        return [.. copies.Select(c => c.Result)];
    }

    // the file values this store made for a transaction under way (NodeFileCopyAction), which FileProperty lets
    // through the guard that keeps a file value written from outside from naming a stored file
    readonly ConditionalWeakTable<FileValue, object> _storeMadeFiles = new();
    internal bool IsStoreMadeFile(FileValue value) => _storeMadeFiles.TryGetValue(value, out _);

    /// <summary>
    /// Gives each file copy of the transaction (NodeFileCopyAction) the value its target gets, before the transaction
    /// takes its lock, so no file is read or written under it: the source's file, shared where the target's store keeps
    /// it by its hash (IFileStoreSharing), else its bytes stored again in the target's store. Null when it copies none.
    /// </summary>
    async Task<List<NodeFileCopyAction>?> resolveFileCopiesAsync(TransactionData transaction, QueryContext ctx) {
        List<NodeFileCopyAction>? copies = null;
        foreach (var action in transaction.Actions) {
            if (action is not NodeFileCopyAction copy) continue;
            (copies ??= []).Add(copy);
            if (copy.IsResolved) continue; // by FileCopyAsync, or before a retry
            copy.IsResolved = true;
            if (!Datamodel.Properties.TryGetValue(copy.To.PropertyId, out var prop) || prop is not FilePropertyModel fileProp) throw new Exception("Property is not a file");
            if (!TryGetValue<FileValue>(copy.From, out var source, copy.ReadFrom ?? ctx) || source.IsEmpty) continue;
            var fileStore = getFileStoreOfProperty(fileProp.FileStorageProviderId);
            if (source.StorageId == fileStore.Id && fileStore is IFileStoreSharing sharing && sharing.TryShare(source)) {
                copy.Resolved = FileValue.CopyAndEnsurePropertyPath(source, copy.To);
            } else {
                try {
                    var stream = await getFileStore(source.StorageId).GetFileStream(source);
                    if (!stream.CanSeek) { // a store inserts by the stream's length: a stream of a remote store has none
                        var buffered = new MemoryStream();
                        await stream.CopyToAsync(buffered);
                        await stream.DisposeAsync();
                        buffered.Position = 0;
                        stream = buffered;
                    }
                    await using (stream) {
                        var r = await fileStore.InsertAsync(Guid.NewGuid(), stream, source.Name);
                        copy.Resolved = FileValue.CopyAndEnsurePropertyPath(source.CopyWithStoredFile(fileStore.Id, r.FileId, r.StoreKey, r.FileHash, r.Length), copy.To);
                        copy.Stored = true;
                    }
                } catch (Exception error) {
                    LogWarning("A file could not be copied from " + copy.From + " to " + copy.To + ": " + error.Message);
                    continue;
                }
            }
            _storeMadeFiles.AddOrUpdate(copy.Resolved, copy);
        }
        return copies;
    }
    /// <summary>After the transaction: each copy's result, the bytes of one whose target was not there taken away again,
    /// and what is read from a file read in the background for a copy whose source has not been read yet.</summary>
    void fileCopiesDone(List<NodeFileCopyAction> copies, QueryContext ctx) {
        foreach (var copy in copies) {
            if (copy.Resolved is not { } value) continue;
            // read where the copy went (a draft the context selects), else as the master admin does
            var readWith = TryGetValue<FileValue>(copy.To, out var now, ctx) && now.FileId == value.FileId && now.StorageId == value.StorageId ? ctx
                : TryGetValue(copy.To, out now, QueryContext.MasterAdmin) && now.FileId == value.FileId && now.StorageId == value.StorageId ? QueryContext.MasterAdmin
                : null;
            if (readWith != null) {
                copy.Result = value;
                if (value.FileType == FileType.Image && value.Width == 0 && _fileConversionEngine.CanConvert(value.Format, FileFormat.FileMetaJson)) {
                    enqueueUpdateFileMeta(copy.To, value.FileId, ctx);
                }
                queueFileAnalysisIfMissing(now!, revisionIdOf(copy.To, readWith));
            } else if (copy.Stored) {
                getFileStore(value.StorageId).DeleteAsync(value).GetAwaiter().GetResult(); // the target was not there
            }
        }
    }
    void fileCopiesFailed(List<NodeFileCopyAction> copies) {
        foreach (var copy in copies) {
            if (copy.Stored && copy.Resolved is { } value) {
                try {
                    getFileStore(value.StorageId).DeleteAsync(value).GetAwaiter().GetResult(); // one kept by its hash is left for the sweep
                } catch (Exception error) {
                    LogError("A copied file could not be removed after its transaction failed. ", error);
                }
            }
        }
    }
    public FileValue? UpdateFileMetaIfNotSet(PropertyPath propertyPath, Guid fileId, BasicFileMeta meta, QueryContext? ctx = null) {
        // Console.WriteLine("Possible file meta update for fileId: " + fileId);
        ctx ??= _defaultQueryCtx;
        var nodeGuid = _guids.ValidateAndReturnIntId(propertyPath.NodePath.NodeKey);
        var lockId = RequestLockAsync(nodeGuid, 1000, 1000).GetAwaiter().GetResult();
        try {
            if (!TryGetValue<FileValue>(propertyPath, out var fileValue, ctx)) return null; // file is deleted
            if (fileValue.FileId != fileId) return null; // file have changed
            if (fileValue.Width > 0) return fileValue; // meta is already set
            // Console.WriteLine("File meta is not set... " + fileId);
            // what the store measured of a file already written, so not checked for write access
            var t = new TransactionData { SystemWrite = true };
            t.LockExcemptions = [lockId];
            var metaJson = withTechnicalMeta(fileValue, meta);
            var isDifferent =
                fileValue.MetaJSON != metaJson ||
                fileValue.Width != meta.Width ||
                fileValue.Height != meta.Height;
            if (isDifferent) {
                fileValue = fileValue.Copy();
                fileValue.Width = meta.Width;
                fileValue.Height = meta.Height;
                fileValue.MetaJSON = metaJson;
                t.ForceUpdateProperty(propertyPath, fileValue);
                Execute(t, false, false, ctx);
                // Console.WriteLine("File meta updated for fileId: " + fileId);
            } else {
                // Console.WriteLine("File meta is already up to date for fileId: " + fileId);
            }
            return fileValue;
        } finally {
            ReleaseLock(lockId);
        }
    }
    static string withTechnicalMeta(FileValue fileValue, BasicFileMeta basic) {
        var meta = fileValue.GetMeta().AsKindFor(fileValue.FileType);
        meta.Technical = null;
        if (!string.IsNullOrWhiteSpace(basic.AllMetaJson)) {
            try {
                using var document = System.Text.Json.JsonDocument.Parse(basic.AllMetaJson);
                meta.Technical = document.RootElement.Clone();
            } catch (System.Text.Json.JsonException) { }
        }
        if (meta is MediaFileMeta media && basic.Duration > TimeSpan.Zero) media.Duration = basic.Duration;
        var nothingButTechnical = !FileValueMeta.IsTyped(fileValue.MetaJSON) && meta is not MediaFileMeta { Duration: not null };
        if (meta.Technical == null && nothingButTechnical) return string.Empty;
        return meta.ToJson();
    }
    void enqueueUpdateFileMeta(PropertyPath propertyPath, Guid fileId, QueryContext? ctx = null) {
        ThreadPool.QueueUserWorkItem(async _ => {
            try {
                await Task.Delay(5000); // giving time for other image reads to update meta first, so we can avoid loading image twice
                await updateFileMeta(propertyPath, fileId, 10000, ctx);
            } catch (Exception ex) {
                LogError("Error updating file meta: " + ex.ToString(), ex);
            }
        });
    }
    async Task<FileValue?> updateFileMeta(PropertyPath propertyPath, Guid fileId, int maxWaitForMetaUpdate, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        if (!TryGetValue<FileValue>(propertyPath, out var fileValue, ctx)) return null;
        if (fileValue.Width > 0) return fileValue; // meta is already set
        if (!_fileConversionEngine.CanConvert(fileValue.Format, FileFormat.FileMetaJson)) return null; // no converter reads it, an SVG without one: the file is stored all the same
        FileAdjustmentMeta adj = new();
        var conversionResult = await GetFileStreamAndState(propertyPath, adj, maxWaitForMetaUpdate, ctx);
        if (!conversionResult.IsReady) {
            await _fileConversionEngine.CancelRunning(conversionResult.ConversionId, false);
            return null;
        }
        var meta = BasicFileMeta.FromBytes(conversionResult.GetBytes());
        if (meta == null) return null;
        return UpdateFileMetaIfNotSet(propertyPath, fileId, meta, ctx);
    }

    /// <summary>
    /// Takes the file out of the property, in the revision the context reads. The stored file is left for the sweep of
    /// unreferenced files (the job delete-unreferenced-files), as it is when an upload replaces a file or a node is
    /// deleted: other values may hold it too, the node's other revisions first, as a revision is made of its source's
    /// values.
    /// </summary>
    public Task FileDeleteAsync(PropertyPath propertyPath, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        if (!TryGetValue<FileValue>(propertyPath, out var fileValue, ctx)) throw new Exception("File property not found");
        if (fileValue.IsEmpty) return Task.CompletedTask;
        var t = new TransactionData();
        t.ForceUpdateProperty(propertyPath, FileValue.Empty);
        Execute(t, false, true, ctx);
        return Task.CompletedTask;
    }
    public Task<Stream> GetFileStream(FileValue value) {
        if (value.IsEmpty) throw new Exception("File value is empty");
        return getFileStore(value.StorageId).GetFileStream(value);
    }
    public bool TryGetLocalFilePath(FileValue value, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string path) {
        path = null;
        if (value.IsEmpty) return false;
        return getFileStore(value.StorageId).TryGetLocalFilePath(value, out path) && File.Exists(path);
    }
    public Task<bool> FileExistsAsync(FileValue value) {
        if (value.IsEmpty) return Task.FromResult(false);
        return getFileStore(value.StorageId).ContainsFileAsync(value);
    }
    public async Task<FileValue> FileDownloadAsync(PropertyPath propertyPath, Stream outStream, QueryContext? ctx = null) {
        var fileValue = GetValue<FileValue>(propertyPath, ctx);
        if (fileValue.IsEmpty) throw new Exception("File value is empty");
        var fileStore = getFileStore(fileValue.StorageId);
        await fileStore.ExtractAsync(fileValue, outStream);
        return fileValue;
    }
    public async Task<bool> IsFileUploadedAndAvailableAsync(PropertyPath propertyPath, QueryContext? ctx = null) {
        var fileValue = GetValue<FileValue>(propertyPath, ctx);
        if (fileValue.IsEmpty) return false;
        var fileStore = getFileStore(fileValue.StorageId);
        return await fileStore.ContainsFileAsync(fileValue);
    }
    public bool FileStoreSupportsMultipartUploads(PropertyPath propertyPath) {
        if (!Datamodel.Properties.TryGetValue(propertyPath.PropertyId, out var prop)) throw new Exception("Property not found");
        if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
        var fileProp = (FilePropertyModel)prop;
        var fileStore = getFileStoreOfProperty(fileProp.FileStorageProviderId);
        return fileStore is IFileStoreMultiPartSupport;
    }
    public async Task<Guid> InitiateMultipartUploadAsync(PropertyPath propertyPath, string fileName, QueryContext? ctx = null) {
        await _uploads.removeOldSessions();
        ctx ??= _defaultQueryCtx;
        if (!Datamodel.Properties.TryGetValue(propertyPath.PropertyId, out var prop)) throw new Exception("Property not found");
        if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
        var fileProp = (FilePropertyModel)prop;
        ensureMayWriteFile(propertyPath, ctx);
        if (getFileStoreOfProperty(fileProp.FileStorageProviderId) is not IFileStoreMultiPartSupport fileStore)
            throw new Exception("File store does not support multipart upload");
        var newFileId = Guid.NewGuid();
        var storeKey = await fileStore.InitiatePartialUpload(newFileId, fileName);
        var fileValue = FileValue.CreateNew(fileName, 0, string.Empty, fileStore.Id, newFileId, storeKey, propertyPath);
        _uploads.AddSession(fileValue, fileStore.HashAlgorithm);
        return fileValue.FileId;
    }
    public async Task AppendMultipartUploadAsync(Guid fileId, byte[] data, int length) {
        var session = _uploads.getSession(fileId);
        var fileKey = FileValue.GetFileKeyData(session.FileValue);
        await _uploads.getMultiPartStore(session).AppendDataAsync(fileId, fileKey, data, length);
        session.Hash.AppendData(data, 0, length);
        var f = session.FileValue;
        var key = FileValue.GetFileKeyData(f);
        var newFileValue = FileValue.CreateNew(f.Name, f.Size + length, f.Hash, f.StorageId, f.FileId, key, f.PropertyPath!);
        session.FileValue = newFileValue;
    }
    public async Task<FileValue> FinalizeMultipartUploadAsync(Guid fileId, int? maxWaitForMetaUpdate = null, QueryContext? ctx = null) {
        ctx ??= _defaultQueryCtx;
        var session = _uploads.getSession(fileId);
        FileValue fileValue;
        var propertyPath = session.FileValue.PropertyPath;
        if (propertyPath == null) throw new Exception("File value does not have a property path");
        if (!Datamodel.Properties.TryGetValue(propertyPath.PropertyId, out var prop)) throw new Exception("Property not found");
        if (prop.PropertyType != PropertyType.File) throw new Exception("Property is not a file");
        var fileHash = Convert.ToHexString(session.Hash.GetHashAndReset());
        _uploads.removeSession(fileId);
        var f = session.FileValue;
        // a store keeping one copy per hash may answer with the copy it already had
        var r = await _uploads.getMultiPartStore(session).CompletePartialUpload(f.FileId, FileValue.GetFileKeyData(f), fileHash, f.Size);
        fileValue = FileValue.CreateNew(f.Name, r.Length, r.FileHash, f.StorageId, r.FileId, r.StoreKey, propertyPath);
        var t = new TransactionData();
        t.ForceUpdateProperty(propertyPath, fileValue);
        Execute(t, false, false, ctx);
        return await updateMetaIfRelevant(fileValue, maxWaitForMetaUpdate, ctx);
    }
    public async Task CancelMultipartUpload(Guid fileId) {
        var session = _uploads.getSession(fileId);
        _uploads.removeSession(fileId);
        var fileStore = _uploads.getMultiPartStore(session);
        await fileStore.DeleteAsync(session.FileValue);
    }

    // uploads insert into the file store before the transaction referencing them executes, so a file
    // this young may look unreferenced while it is being linked up; such files are always kept
    static readonly TimeSpan _unreferencedFileGracePeriod = TimeSpan.FromMinutes(15);
    /// <summary>
    /// Deletes every file in the container's file stores that no current node references, along with
    /// folders left empty. Only stores implementing <see cref="IFileStoreDeleteUnreferenced"/> are
    /// cleaned. References are collected from every node including all revisions and embedded
    /// objects, plus in-flight uploads, and files younger than a grace period are kept unless asked for, so
    /// the call is safe while the store is in use. With <paramref name="countOnly"/> nothing is
    /// deleted and the result reports what a real run would have deleted. With
    /// <paramref name="includeRecentFiles"/> the files of the grace period count too, which is only safe
    /// while nothing is being uploaded: an upload's file is written before a node points at it.
    /// <paramref name="onProgress"/> is called with a phase description and a 0-100 percentage.
    /// With <paramref name="keepHistoryFiles"/> every log file is read as well, and a file only an older
    /// version of a node refers to is kept and counted on its own (<see cref="DeleteUnReferenceResult.HistoryFiles"/>)
    /// instead of counting as unreferenced: much slower, as the whole log is read.
    /// </summary>
    public async Task<DeleteUnReferenceResult> DeleteUnreferencedFilesAsync(bool countOnly, bool includeRecentFiles = false, Action<string, int>? onProgress = null, CancellationToken cancellationToken = default, bool keepHistoryFiles = false) {
        validateDatabaseState();
        var activityId = RegisterActvity(DataStoreActivityCategory.RunningTask, countOnly ? "Counting unreferenced files" : "Deleting unreferenced files");
        try {
            var lastPct = -1;
            var lastDescription = string.Empty;
            void report(string description, int pct) {
                // the same percentage with a new description still counts: the closing message
                // arrives when the last batch has already reported 100
                if (pct == lastPct && description == lastDescription) return;
                lastPct = pct;
                lastDescription = description;
                UpdateActivity(activityId, description, pct);
                onProgress?.Invoke(description, pct);
            }
            DateTime? cutoffUtc = includeRecentFiles ? null : DateTime.UtcNow - _unreferencedFileGracePeriod;
            var stores = _fileStores.Values.Append(_implicitFileStore).DistinctBy(s => s.Id).OfType<IFileStoreDeleteUnreferenced>().ToArray();
            if (stores.Length == 0) return new DeleteUnReferenceResult(0, 0, 0) { HistoryExamined = keepHistoryFiles };
            var cleanable = stores.ToDictionary(s => s.Id);
            var nodesEnd = keepHistoryFiles ? 10 : 50;
            var sweepStart = keepHistoryFiles ? 60 : 50;
            // One set for all stores: stores sharing a folder (see Location) must each keep the files the
            // others reference. A reference from a store elsewhere can only ever keep a file, never take one.
            var valid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            async Task addReference(FileValue fileValue) {
                if (!cleanable.TryGetValue(fileValue.StorageId, out var store)) return; // store missing or not cleanable
                valid.Add(await store.GetInternalReference(fileValue));
            }
            var fileValues = new List<FileValue>();
            // every node, those still waiting for the log included: one of them may be the only
            // reference to an old file
            var ids = _nodes.AllIds();
            const int batchSize = 1000;
            for (var offset = 0; offset < ids.Length; offset += batchSize) {
                cancellationToken.ThrowIfCancellationRequested();
                fileValues.Clear();
                var end = Math.Min(offset + batchSize, ids.Length);
                _lock.EnterReadLock();
                try {
                    for (var i = offset; i < end; i++) {
                        if (_nodes.TryGet(ids[i], out var node, out _)) collectFileValues(node, fileValues);
                    }
                } finally {
                    _lock.ExitReadLock();
                }
                foreach (var fileValue in fileValues) await addReference(fileValue);
                report("Collecting file references", (int)(end * (long)nodesEnd / ids.Length));
            }
            foreach (var fileValue in _uploads.GetActiveFileValues()) await addReference(fileValue);
            HashSet<string>? history = null;
            if (keepHistoryFiles) {
                history = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var batch in fileValuesOfLogFiles(pct => report("Reading the history in the log files", nodesEnd + pct * (sweepStart - nodesEnd) / 100), cancellationToken)) {
                    foreach (var fileValue in batch) {
                        if (cleanable.TryGetValue(fileValue.StorageId, out var store)) history.Add(await store.GetInternalReference(fileValue));
                    }
                }
            }
            long bytes = 0; int files = 0, folders = 0;
            long activeBytes = 0, historyBytes = 0, recentBytes = 0;
            int activeFiles = 0, historyFiles = 0, recentFiles = 0;
            // one sweep per folder: stores sharing one are walked once, so nothing is counted twice
            var locations = stores.DistinctBy(s => s.Location).ToArray();
            for (var i = 0; i < locations.Length; i++) {
                cancellationToken.ThrowIfCancellationRequested();
                var store = locations[i];
                var storeNo = i; // captured by the progress callback below
                var description = (countOnly ? "Scanning file store " : "Cleaning file store ") + (i + 1) + " of " + locations.Length;
                var result = await store.DeleteUnreferenced(valid, countOnly, cutoffUtc,
                    (processed, total) => report(description, sweepStart + (int)((storeNo + (total == 0 ? 1.0 : (double)processed / total)) * (100 - sweepStart) / locations.Length)),
                    cancellationToken, history);
                bytes += result.TotalBytesDeleted;
                files += result.TotalFilesDeleted;
                folders += result.TotalFoldersDeleted;
                activeBytes += result.ActiveBytes; activeFiles += result.ActiveFiles;
                historyBytes += result.HistoryBytes; historyFiles += result.HistoryFiles;
                recentBytes += result.RecentBytes; recentFiles += result.RecentFiles;
            }
            report(countOnly ? "Count completed" : "Cleanup completed", 100);
            return new DeleteUnReferenceResult(bytes, files, folders) {
                ActiveFiles = activeFiles, ActiveBytes = activeBytes,
                HistoryExamined = keepHistoryFiles, HistoryFiles = historyFiles, HistoryBytes = historyBytes,
                RecentFiles = recentFiles, RecentBytes = recentBytes,
            };
        } finally {
            DeRegisterActivity(activityId);
        }
    }
    /// <summary>
    /// The file values of every node version the log files hold - the numbered log files and the secondary
    /// log, which is all a node's history can be read from - in batches. Every transaction is read and each
    /// node of a type that may carry a file is decoded, so it takes as long as the logs are big.
    /// </summary>
    IEnumerable<List<FileValue>> fileValuesOfLogFiles(Action<int> onPercent, CancellationToken cancellationToken) {
        var types = GetNodeTypeIdsThatMayContainFiles();
        if (types.Count == 0) yield break;
        if (_wal.GetQueueActionCount() > 0) FlushToDisk(false, 0);
        var logs = new List<(IHistoryLogFile File, long Format, Guid FileId, long Length)>();
        void add(IHistoryLogFile file) {
            var length = file.Length();
            if (length > 0 && LogTransactions.Header(file) is { } header) logs.Add((file, header.version, header.fileId, length));
        }
        foreach (var key in FileKeyUtility.WAL_GetAllFileKeys(_io)) {
            add(key.IsSameKey(_wal.FileKey) ? new ActiveLogFile(() => _wal, false) : new ClosedLogFile(_io, key));
        }
        var secondaryKey = FileKeyUtility.WAL_GetSecondaryFileKey();
        if (_wal.HasSecondaryStream) add(new ActiveLogFile(() => _wal, true));
        else if (_ioLog2.Exists(secondaryKey)) add(new ClosedLogFile(_ioLog2, secondaryKey));
        var total = Math.Max(1, logs.Sum(l => l.Length));
        long done = 0;
        var noProperties = new HashSet<Guid>();
        var batch = new List<FileValue>();
        foreach (var log in logs) {
            var window = new LogWindow(log.File, log.Length);
            var cipher = LogCipherOf(log.File, log.Format, log.FileId);
            var pos = LogFileScan.HeaderLength;
            while (pos < log.Length) {
                cancellationToken.ThrowIfCancellationRequested();
                var result = LogTransactions.Read(window, pos, log.Format, noProperties, out var transaction, out var next, cipher);
                if (result == ParseResult.Incomplete) break;
                if (result == ParseResult.Damaged) {
                    pos = Math.Max(next, pos + 1);
                    continue;
                }
                // adds only: what a remove takes away was added earlier in the same file
                foreach (var action in transaction!.Actions) {
                    if (action is not LoggedNodeAction { Operation: PrimitiveOperation.Add } node || !types.Contains(node.Head.Type)) continue;
                    var bytes = new byte[node.Length];
                    if (!LoggedNodes.Read(log.File, cipher, node.Position, node.Length, bytes)) continue;
                    try {
                        collectFileValues(FromBytes.NodeData(Datamodel, new MemoryStream(bytes, false), null), batch);
                    } catch (Exception error) when (error is not OperationCanceledException) {
                        // a version the datamodel can no longer read: history cannot show it either
                    }
                }
                pos = transaction.End;
                if (batch.Count >= 1000) {
                    yield return batch;
                    batch = [];
                }
                onPercent((int)((done + Math.Min(pos, log.Length)) * 100 / total));
            }
            // a truncation or a revert under way swaps and cuts the log files: what was read is then not all of it
            if (LogTransactions.Header(log.File)?.fileId != log.FileId) throw new Exception("The log files changed while they were read. Run the check again. ");
            done += log.Length;
        }
        if (batch.Count > 0) yield return batch;
    }
    /// <summary>The file values of a node, each with the id of the revision holding it (null for a node without revisions),
    /// a published revision's first.</summary>
    static void collectFileValuesByRevision(INodeData node, List<(FileValue Value, Guid? Revision)> into) {
        var values = new List<FileValue>();
        if (node is not NodeDataRevisions revisions) {
            collectFileValues(node, values);
            into.AddRange(values.Select(v => (v, (Guid?)null)));
            return;
        }
        foreach (var revision in revisions.Revisions.OrderBy(r => r.RevisionType == RevisionType.Published ? 0 : 1)) {
            values.Clear();
            collectFileValues(revision, values);
            Guid? id = revision.RevisionId == Guid.Empty ? null : revision.RevisionId;
            into.AddRange(values.Select(v => (v, id)));
        }
    }
    static void collectFileValues(INodeData node, List<FileValue> into) {
        if (node is NodeDataRevisions revisions) { // revision containers hold no values of their own
            foreach (var revision in revisions.Revisions) collectFileValues(revision, into);
            return;
        }
        foreach (var entry in node.Values) {
            if (entry.Value is FileValue fileValue) {
                if (!fileValue.IsEmpty) into.Add(fileValue);
            } else if (entry.Value is IInnerNodeDataMap innerNodes) {
                foreach (var inner in innerNodes) collectFileValues(inner, into);
            }
        }
    }

    readonly record struct FileValueRef(Guid NodeId, Guid NodeTypeId, string PropertyPath, FileValue Value);
    /// <summary>
    /// The ids of every node type whose nodes may carry a file value: types with a file property of
    /// their own, and types that embed such a type, transitively. Inherited properties count, so a
    /// descendant of a file carrying type is included as well. The inner types of an embedded
    /// property are expanded with their descendants, which can only widen the set - a scan built on
    /// it may check a few nodes that turn out to hold no files, but never misses one that does.
    /// </summary>
    internal HashSet<Guid> GetNodeTypeIdsThatMayContainFiles() {
        var mayContainFiles = new HashSet<Guid>();
        var embeddedTypesByType = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var nodeType in Datamodel.NodeTypes.Values) {
            var embedded = new HashSet<Guid>();
            foreach (var property in nodeType.AllProperties.Values) {
                if (property.PropertyType == PropertyType.File) {
                    mayContainFiles.Add(nodeType.Id);
                } else if (property is EmbeddedPropertyModel embeddedProperty) {
                    foreach (var innerTypeId in embeddedProperty.InnerNodeTypes) {
                        embedded.Add(innerTypeId);
                        if (Datamodel.NodeTypes.TryGetValue(innerTypeId, out var innerType))
                            foreach (var descendantId in innerType.ThisAndDescendingTypes.Keys) embedded.Add(descendantId);
                    }
                }
            }
            embeddedTypesByType[nodeType.Id] = embedded;
        }
        // a type also carries files when any type it can embed does: repeated until nothing new is
        // found, so chains of embedded types are followed without recursing into a type cycle
        for (var changed = true; changed;) {
            changed = false;
            foreach (var kv in embeddedTypesByType) {
                if (mayContainFiles.Contains(kv.Key)) continue;
                if (!kv.Value.Any(mayContainFiles.Contains)) continue;
                mayContainFiles.Add(kv.Key);
                changed = true;
            }
        }
        return mayContainFiles;
    }
    /// <summary>
    /// Checks every file value in the database against the file store it points at and reports the
    /// ones whose file is not there. Only nodes of types that may carry a file value are loaded (see
    /// <see cref="GetNodeTypeIdsThatMayContainFiles"/>), in batches, and every value is checked with
    /// the file store ContainsFile, which also fails a file whose stored size no longer matches.
    /// The listed detail is capped at <see cref="MissingFilesResult.MaxListed"/> entries; the counts
    /// always cover everything checked. <paramref name="onProgress"/> is called with a phase
    /// description and a 0-100 percentage.
    /// </summary>
    public async Task<MissingFilesResult> FindMissingFilesAsync(Action<string, int>? onProgress = null, CancellationToken cancellationToken = default) {
        validateDatabaseState();
        var activityId = RegisterActvity(DataStoreActivityCategory.RunningTask, "Checking for missing files");
        try {
            var lastPct = -1;
            var lastDescription = string.Empty;
            void report(string description, int pct) {
                // the same percentage with a new description still counts: the closing message
                // arrives when the last batch has already reported 100
                if (pct == lastPct && description == lastDescription) return;
                lastPct = pct;
                lastDescription = description;
                UpdateActivity(activityId, description, pct);
                onProgress?.Invoke(description, pct);
            }
            report("Identifying types with file properties", 0);
            var result = new MissingFilesResult();
            var nodeIds = nodeIdsThatMayContainFiles(cancellationToken);
            if (nodeIds == null) {
                report("No file properties in the datamodel", 100);
                return result;
            }
            if (nodeIds.Length == 0) {
                report("No nodes with file properties", 100);
                return result;
            }
            var description = "Checking files of " + nodeIds.Length + (nodeIds.Length == 1 ? " node" : " nodes");
            var missing = new List<MissingFileInfo>();
            var fileValues = new List<FileValueRef>();
            const int batchSize = 500;
            for (var offset = 0; offset < nodeIds.Length; offset += batchSize) {
                cancellationToken.ThrowIfCancellationRequested();
                fileValues.Clear();
                var end = Math.Min(offset + batchSize, nodeIds.Length);
                readFileValueRefs(nodeIds, offset, end, fileValues);
                foreach (var fileValue in fileValues) {
                    cancellationToken.ThrowIfCancellationRequested();
                    result.FilesChecked++;
                    string? reason = null;
                    try {
                        var fileStore = getFileStore(fileValue.Value.StorageId);
                        if (!await fileStore.ContainsFileAsync(fileValue.Value)) reason = "Not found in the file store, or its size does not match";
                    } catch (Exception err) {
                        reason = err.Message; // an unreachable or unknown file store is a missing file too
                    }
                    if (reason == null) continue;
                    result.MissingCount++;
                    result.MissingBytes += fileValue.Value.Size;
                    if (missing.Count < MissingFilesResult.MaxListed) {
                        missing.Add(new MissingFileInfo {
                            NodeId = fileValue.NodeId,
                            NodeType = Datamodel.NodeTypes.TryGetValue(fileValue.NodeTypeId, out var t) ? t.FullName : fileValue.NodeTypeId.ToString(),
                            Property = fileValue.PropertyPath,
                            FileName = fileValue.Value.Name,
                            Size = fileValue.Value.Size,
                            FileId = fileValue.Value.FileId,
                            StorageId = fileValue.Value.StorageId,
                            Reason = reason,
                        });
                    } else {
                        result.ListTruncated = true;
                    }
                }
                result.NodesScanned = end;
                report(description, (int)(end * 100L / nodeIds.Length));
            }
            result.Missing = [.. missing];
            report("Check completed", 100);
            return result;
        } finally {
            DeRegisterActivity(activityId);
        }
    }
    /// <summary>
    /// Measures how much of the file stores holds the same content more than once: the stored files
    /// the file values point at (one per file id and store), grouped by the hash and size recorded on
    /// the values, within each store. No file is read, so it is quick even for big stores, and it trusts
    /// the recorded hashes. Values of every node that may carry a file are counted, revisions and
    /// embedded objects included, so it also reports how many values already share a stored file.
    /// The groups are listed by wasted bytes, capped at <see cref="DuplicateFilesResult.MaxListed"/>.
    /// <paramref name="onProgress"/> is called with a phase description and a 0-100 percentage.
    /// </summary>
    public async Task<DuplicateFilesResult> FindDuplicateFilesAsync(Action<string, int>? onProgress = null, CancellationToken cancellationToken = default) {
        validateDatabaseState();
        var activityId = RegisterActvity(DataStoreActivityCategory.RunningTask, "Looking for duplicate files");
        try {
            var lastPct = -1;
            var lastDescription = string.Empty;
            void report(string description, int pct) {
                if (pct == lastPct && description == lastDescription) return;
                lastPct = pct;
                lastDescription = description;
                UpdateActivity(activityId, description, pct);
                onProgress?.Invoke(description, pct);
            }
            report("Identifying types with file properties", 0);
            var result = new DuplicateFilesResult();
            var nodeIds = nodeIdsThatMayContainFiles(cancellationToken);
            if (nodeIds == null) {
                report("No file properties in the datamodel", 100);
                return result;
            }
            if (nodeIds.Length == 0) {
                report("No nodes with file properties", 100);
                return result;
            }
            var description = "Reading the file values of " + nodeIds.Length + (nodeIds.Length == 1 ? " node" : " nodes");
            var stored = new Dictionary<(Guid StoreId, Guid FileId), StoredFile>();
            var paths = new Dictionary<string, string>(); // property paths repeat endlessly: one string each
            var fileValues = new List<FileValueRef>();
            const int batchSize = 1000;
            for (var offset = 0; offset < nodeIds.Length; offset += batchSize) {
                cancellationToken.ThrowIfCancellationRequested();
                fileValues.Clear();
                var end = Math.Min(offset + batchSize, nodeIds.Length);
                readFileValueRefs(nodeIds, offset, end, fileValues);
                foreach (var r in fileValues) {
                    var value = r.Value;
                    result.ValuesChecked++;
                    if (value.Hash.Length == 0) { result.ValuesWithoutHash++; continue; }
                    var storeId = value.StorageId; // Guid.Empty is the implicit store, a store of its own
                    if (!stored.TryGetValue((storeId, value.FileId), out var file)) {
                        if (!paths.TryGetValue(r.PropertyPath, out var path)) paths[r.PropertyPath] = path = r.PropertyPath;
                        stored[(storeId, value.FileId)] = file = new StoredFile(storeId, value.Hash, value.Size, r.NodeTypeId, path, value.Name);
                    }
                    file.Values++;
                }
                result.NodesScanned = end;
                report(description, (int)(end * 90L / nodeIds.Length));
            }
            report("Comparing contents", 90);
            var groups = new List<DuplicateFileGroup>();
            foreach (var content in stored.Values.GroupBy(f => (f.StoreId, Hash: f.Hash.ToUpperInvariant(), f.Size))) {
                cancellationToken.ThrowIfCancellationRequested();
                var copies = content.ToArray();
                result.DistinctContents++;
                foreach (var file in copies) {
                    result.StoredFiles++;
                    result.StoredBytes += file.Size;
                    result.SharedValues += file.Values - 1;
                    result.SharedBytes += (file.Values - 1) * file.Size;
                }
                if (copies.Length < 2) continue;
                var group = new DuplicateFileGroup {
                    StorageId = content.Key.StoreId,
                    Hash = content.Key.Hash,
                    Size = content.Key.Size,
                    Copies = copies.Length,
                    Values = copies.Sum(f => f.Values),
                    DuplicateBytes = (copies.Length - 1) * content.Key.Size,
                    Examples = [.. copies.Take(DuplicateFileGroup.MaxExamples).Select(describe)],
                };
                result.DuplicateFiles += copies.Length - 1;
                result.DuplicateBytes += group.DuplicateBytes;
                groups.Add(group);
            }
            result.Groups = [.. groups.OrderByDescending(g => g.DuplicateBytes).ThenByDescending(g => g.Copies).Take(DuplicateFilesResult.MaxListed)];
            result.ListTruncated = groups.Count > DuplicateFilesResult.MaxListed;
            report("Analysis completed", 100);
            return result;
        } finally {
            DeRegisterActivity(activityId);
        }
        string describe(StoredFile file) {
            var type = Datamodel.NodeTypes.TryGetValue(file.ExampleNodeTypeId, out var t) ? t.CodeName : file.ExampleNodeTypeId.ToString();
            return type + "." + file.ExamplePath + " - " + file.ExampleName;
        }
    }
    sealed class StoredFile(Guid storeId, string hash, long size, Guid exampleNodeTypeId, string examplePath, string exampleName) {
        public Guid StoreId { get; } = storeId;
        public string Hash { get; } = hash;
        public long Size { get; } = size;
        // the first value found pointing at the file, to name the file by in a report
        public Guid ExampleNodeTypeId { get; } = exampleNodeTypeId;
        public string ExamplePath { get; } = examplePath;
        public string ExampleName { get; } = exampleName;
        public int Values;
    }
    /// <summary>The nodes of every type that may carry a file value (see
    /// <see cref="GetNodeTypeIdsThatMayContainFiles"/>); null when the datamodel has no file property.</summary>
    int[]? nodeIdsThatMayContainFiles(CancellationToken cancellationToken) {
        var typeIds = GetNodeTypeIdsThatMayContainFiles();
        if (typeIds.Count == 0) return null;
        var ids = new HashSet<int>();
        foreach (var typeId in typeIds) {
            cancellationToken.ThrowIfCancellationRequested();
            // descendants are not included: they carry the inherited file property themselves,
            // so they are in typeIds already and are enumerated on their own turn
            foreach (var id in _definition.GetAllIdsForTypeNoAccessControl(typeId, false).Enumerate()) ids.Add(id);
        }
        return [.. ids];
    }
    /// <summary>The file values of the nodes from <paramref name="from"/> up to <paramref name="to"/>,
    /// read in one go under the read lock.</summary>
    void readFileValueRefs(int[] nodeIds, int from, int to, List<FileValueRef> into) {
        _lock.EnterReadLock();
        try {
            for (var i = from; i < to; i++) {
                if (_nodes.TryGet(nodeIds[i], out var node, out _)) collectFileValueRefs(node, node.Id, node.NodeType, string.Empty, into);
            }
        } finally {
            _lock.ExitReadLock();
        }
    }
    void collectFileValueRefs(INodeData node, Guid rootNodeId, Guid rootNodeTypeId, string prefix, List<FileValueRef> into) {
        if (node is NodeDataRevisions revisions) { // revision containers hold no values of their own
            foreach (var revision in revisions.Revisions) collectFileValueRefs(revision, rootNodeId, rootNodeTypeId, prefix, into);
            return;
        }
        foreach (var entry in node.Values) {
            if (entry.Value is not FileValue && entry.Value is not IInnerNodeDataMap) continue;
            var name = Datamodel.Properties.TryGetValue(entry.PropertyId, out var property) ? property.CodeName : entry.PropertyId.ToString();
            var path = prefix.Length == 0 ? name : prefix + "." + name;
            if (entry.Value is FileValue fileValue) {
                if (!fileValue.IsEmpty) into.Add(new FileValueRef(rootNodeId, rootNodeTypeId, path, fileValue));
            } else if (entry.Value is IInnerNodeDataMap innerNodes) {
                foreach (var inner in innerNodes) collectFileValueRefs(inner, rootNodeId, rootNodeTypeId, path, into);
            }
        }
    }
}
