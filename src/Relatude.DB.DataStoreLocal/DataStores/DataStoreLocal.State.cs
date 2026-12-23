using Microsoft.CodeAnalysis.CSharp.Syntax;
using Relatude.DB.Common;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Stores;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.IO;
using Relatude.DB.Transactions;
using System;
using System.Diagnostics;
using System.Transactions;
using static System.Runtime.InteropServices.JavaScript.JSType;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    void updateNodeDataPositionInLogFile(ReadOnlySpan<(int id, NodeSegment segment)> segments) {
        // this happens when nodes are added or updated, and the new data is written to the log file
        _nodes.UpdateNodeDataPositionsInLogFile(segments);
    }
    // 1001 added the number of actions in the log, 1002 the embedded and marked deleted node counts, 1003 the users'
    // types to the native model (a user read back from an older file was anonymous, and a user, group, collection or
    // culture updated had lost its relations there). An older file cannot be read as this one: it is deleted at open,
    // keeping the indexes, and the state rebuilt from the log (see deleteIncompleteAndLegacyStateFiles).
    // 1004 added which nodes hold mirrors (MirrorRegistry). A 1003 file is read as it is: no database written before
    // could hold a mirror, so it says there were none when it was saved, and the log read after it adds those made since.
    int _stateFileVersion = 1004;
    const int _stateFileVersionBeforeMirrors = 1003;
    static readonly int[] _stateFileVersionsRebuiltFromLog = [1000, 1001, 1002];
    Guid getCheckSumForStateFileAndIndexes() {
        // anything that can affect indexes or state file:
        // (polymorphic serialization with provenance stripped, so index-affecting property settings
        // count while moving a type between datamodel sources or renaming a source does not)
        var s = Datamodels.DatamodelJson.SerializeForChecksum(Datamodel);
        s += System.Text.Json.JsonSerializer.Serialize(_stateFileVersion);
        // which engine each index kind defaults to, by id and by type: pointing a default at another
        // engine (or at memory) changes where the indexes live, so the state and every index start
        // over. An engine's memory budget is deliberately left out - tuning it must not force that.
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultValueIndex);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultValueEngine?.TypeName);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultTextIndex);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultTextEngine?.TypeName);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultVectorIndex);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.DefaultVectorEngine?.TypeName);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.EnableTextIndexByDefault);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.PersistedValueIndexFolderPath);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.EnableSemanticIndexByDefault);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.CultureSensitiveTextIndex);
        s += System.Text.Json.JsonSerializer.Serialize(_settings.StateStore);
        return s.GenerateHashGuid();
        //var g = s.GenerateGuid();
        //Log(SystemLogEntryType.Info, "Model hash: " + g);
        //File.WriteAllText("C:\\WAF_Temp\\" + g, s);
        //return g;
    }
    void saveMainState(long activityId) {
        var oldStateFileKeys = FileKeyUtility.State_GetAllFileKeys(IOIndex);
        var stateFileKey = FileKeyUtility.State_NextFileKey(oldStateFileKeys);
        UpdateActivity(activityId, "Opening " + stateFileKey.AsKeyString() + "...");
        IOIndex.DeleteFileIfItExists(stateFileKey); // safety, the state must never be appended to an existing file
        using (var stream = IOIndex.OpenAppend(stateFileKey)) {
            stream.WriteVerifiedInt(_stateFileVersion); // fileversion
            stream.WriteVerifiedLong(_wal.LastTimestamp);
            stream.WriteVerifiedLong(_wal.GetPositionAfterLastTransaction());
            stream.WriteGuid(getCheckSumForStateFileAndIndexes()); // must last checksum of dm
            stream.WriteVerifiedLong(_wal.FileSize);
            stream.WriteGuid(_wal.FileId); // must match log file
            UpdateActivity(activityId, "Saving guids");
            _guids.SaveState(stream);
            UpdateActivity(activityId, "Saving addresses");
            _addresses.SaveState(stream);
            UpdateActivity(activityId, "Saving segments");
            _nodes.SaveState(stream);
            UpdateActivity(activityId, "Saving native models");
            _nativeModelStore.SaveState(stream);
            UpdateActivity(activityId, "Saving relations");
            _relations.SaveState(stream);
            UpdateActivity(activityId, "Saving node type index");
            _definition.NodeTypeIndex.SaveState(stream);
            stream.WriteLong(_noPrimitiveActionsInLogThatCanBeTruncated);
            stream.WriteLong(_noPrimitiveActionsInLog);
            stream.WriteLong(_definition.NodeTypeIndex.EmbeddedNodeCount);
            stream.WriteInt(_definition.NodeTypeIndex.MarkedDeletedNodeCount);
            _definition.NodeTypeIndex.Mirrors.SaveState(stream);
            UpdateActivity(activityId, "Saving version chains");
            _wal.SaveChainState(stream); // secondary log version-chain heads; primary heads equal the node segments saved above
            // must be the very last bytes of the file: a numbered state file that does not end with
            // the marker was interrupted mid-write and is deleted at the next open
            stream.WriteGuid(FileKeyUtility.StateFileCompletionMarker);
        }
        // the previous state files (including a legacy unnumbered one) are deleted only after the
        // new file is completely written, so a shutdown mid-write cannot lose the last good state
        foreach (var oldKey in oldStateFileKeys) IOIndex.DeleteFileIfItExists(oldKey);
        _noPrimitiveActionsSinceLastStateSnapshot = 0;
        _noTransactionsSinceLastStateSnapshot = 0;
    }
    void saveIndexesStates(long activityId) {
        UpdateActivity(activityId, "Saving indexes");
        _index.SaveStateForMemoryIndexes(_wal.LastTimestamp, _wal.FileId, (txt, prg) => {
            UpdateActivity(activityId, txt, prg);
        });
    }
    void readState(bool throwOnErrors, Guid currentModelHash, long parentActivityId) {
        var activityId = RegisterActvity(parentActivityId, DataStoreActivityCategory.Opening, "Reading state");
        try {
            readStateInner(throwOnErrors, currentModelHash, activityId);
            syncCultureIndexes(atOpen: true);
        } finally {
            DeRegisterActivity(activityId);
        }
    }
    // State and index snapshots are written to a NEW numbered file on every save, ending with the
    // completion marker, and the previous files are deleted only after the marker is written. A
    // numbered file that does not end with the marker was interrupted by a shutdown mid-write:
    // deleting it here, before anything reads state, makes the reads below fall back to the
    // previous complete file instead of failing and rebuilding everything from the start of the
    // log. Unnumbered files in the old naming format (state.bin, index.[id].bin) carry no marker
    // and cannot be trusted the same way; they are deleted too, so the first open after an upgrade
    // rebuilds from the log and saves fresh numbered files.
    void deleteIncompleteAndLegacyStateFiles() {
        foreach (var fileKey in FileKeyUtility.State_GetNumberedFileKeys(IOIndex).Concat(FileKeyUtility.Index_GetAllNumbered(IOIndex))) {
            if (FileKeyUtility.EndsWithStateFileCompletionMarker(IOIndex, fileKey)) continue;
            IOIndex.DeleteFileIfItExists(fileKey);
            LogInfo("Deleted incomplete state file " + fileKey.AsKeyString() + ", falling back to an older state if available. ");
        }
        string[][] legacyKeys = [FileKeyUtility.State_LegacyFileKey, .. FileKeyUtility.Index_GetAll(IOIndex).Where(k => !FileKeyUtility.Index_IsNumberedFileKey(k))];
        foreach (var fileKey in legacyKeys) {
            if (!IOIndex.Exists(fileKey)) continue;
            IOIndex.DeleteFileIfItExists(fileKey);
            LogInfo("Deleted state file " + fileKey.AsKeyString() + " in the old naming format; the state is rebuilt from the log. ");
        }
        // A state file of an older version cannot be read as this one: from before the counts were kept it cannot say
        // how many actions the log holds, or how many embedded and marked deleted nodes there are; before 1003 its
        // native model lacks the users' types. It goes, and the replay from the beginning rebuilds the state and counts;
        // the indexes keep their files and replay from their own positions. Read as a version mismatch, it would reset
        // and rebuild them all.
        foreach (var fileKey in FileKeyUtility.State_GetNumberedFileKeys(IOIndex)) {
            if (stateFileVersionOf(fileKey) is not int version || !_stateFileVersionsRebuiltFromLog.Contains(version)) continue;
            IOIndex.DeleteFileIfItExists(fileKey);
            LogInfo("Deleted state file " + fileKey.AsKeyString() + " of an older version; the state is rebuilt from the log, the indexes are kept. ");
        }
    }
    int? stateFileVersionOf(string[] stateFileKey) {
        try {
            using var stream = IOIndex.OpenRead(stateFileKey, 0);
            return stream.ReadVerifiedInt();
        } catch {
            return null; // left for the state read, which reports a file it cannot read
        }
    }
    void readStateInner(bool throwOnErrors, Guid currentModelHash, long activityId) {

        // throwing IndexReadException will cause a delete of all state files and a new try of reload

        long stateFileTimestamp;
        long stateFilePositionOfLastTransactionSaved = 0;
        var modelChanged = false; // since the state file was written: what it holds of the native models is the old datamodel's
        WalChainState? persistedChainState = null;
        _noPrimitiveActionsSinceLastStateSnapshot = 0;
        _noTransactionsSinceLastStateSnapshot = 0;
        _noPrimitiveActionsInLogThatCanBeTruncated = 0;
        _noPrimitiveActionsInLog = 0;
        var sw = Stopwatch.StartNew();
        // the log stays open through the whole open, and is read through its own stream: closed, even for a
        // moment, another process could take it while this one loads the indexes and replays
        var walFileSize = _wal.FileSize;
        var walFileId = _wal.FileId;
        deleteIncompleteAndLegacyStateFiles(); // before any state or index file is opened
        // The estimate of the whole open is shared between the three things it reads - the index
        // snapshots, the state snapshot and the log - by how many bytes each is. A fixed split
        // (it used to be half for the indexes) put a rebuild with no snapshots at 50% the moment it
        // began, with the entire replay still ahead. The log counts in full until the state snapshot
        // says where the replay starts, and then only what is left of it: that can only move the
        // estimate forward. Nothing here reaches 100 - the open is done when the store says Open.
        long indexFileBytes = FileKeyUtility.Index_SizeOfAllNumbered(IOIndex);
        var stateFileKey = FileKeyUtility.State_GetNewestFileKey(IOIndex); // incomplete files are already deleted above
        long stateFileBytes = stateFileKey == null ? 0 : IOIndex.GetFileSizeOrZeroIfUnknown(stateFileKey);
        double estimateTotalBytes = Math.Max(1, indexFileBytes + stateFileBytes + walFileSize);
        int estimate(double bytesDone) => (int)Math.Clamp(1 + 98 * bytesDone / estimateTotalBytes, 1, 99);
        LogInfo("Reading indexes:");
        try {
            var lastIndexReadStart = sw.ElapsedMilliseconds;
            _index.ReadStateForMemoryIndexes((txt, prg) => {
                LogInfo(" - " + txt);
                UpdateActivity(activityId, "Reading index " + txt, prg / 2);
                setStartupProgressEstimate(estimate(indexFileBytes * prg / 100d));
            }, walFileId); // could introduce lazy loading of indexes later....
            Engines.BindToWalFile(walFileId, msg => LogInfo(msg));
        } catch (Exception err) {
            var errMsg = "Failed loading memory index states. " + err.Message;
            // A file another process is still holding is not a broken index. Letting it become a
            // StateFileReadException would delete every state and index file and replay the whole log
            // for nothing - and silently, since the rebuild succeeds. Let it out instead, so the
            // caller can wait and open again. See FileOpenRetry.
            if (FileOpenRetry.IsSharingViolation(err)) throw;
            if (err.CausedByOutOfMemory()) {
                // do not try to continue if out of memory, as it will delete state file 
                // throwing this will abort loading process ( as the open method will rethrow it, and not try again after deleting state file )
                throw new Exception(errMsg, err);
            } else {
                // try to continue with loading from log file
                // throwing IndexReadException will cause a delete of all state files and a new try of reload in the open method
                throw new StateFileReadException(errMsg, err);
            }
        }
        rebuildIndexesFromOlderVersion();
        // an engine backed state store replays from its own position, the state file from its own:
        var stateEngine = _stateStore.Engine;
        var stateEngineTimestamp = stateEngine?.GetTimestamp() ?? 0; // after BindToWalFile, which may have reset it
        if (stateFileKey == null || IOIndex.DoesNotExistOrIsEmpty(stateFileKey)) { // no state file, so read from beginning of log file
            stateFileTimestamp = 0;
            LogInfo("No state file. ");
        } else { // read state, before reading rest from log file
            try {
                LogInfo("Reading state file " + stateFileKey.AsKeyString());
                UpdateActivity(activityId, "Reading state file", 0);
                setStartupProgressEstimate(estimate(indexFileBytes));
                byte[] stateBytes;
                using (var fileStream = IOIndex.OpenRead(stateFileKey, 0)) {
                    stateBytes = new byte[fileStream.Length];
                    var off = 0;
                    while (off < stateBytes.Length) {
                        var n = fileStream.ReadInto(stateBytes.AsSpan(off));
                        if (n <= 0) break;
                        off += n;
                    }
                }
                var stream = new BufferReader(stateBytes);
                LogInfo("   State file size: " + stream.Length.ToByteString());
                var version = stream.ReadVerifiedInt();
                if (version != _stateFileVersion && version != _stateFileVersionBeforeMirrors) throw new Exception("   State file version mismatch. ");
                stateFileTimestamp = stream.ReadVerifiedLong();
                stateFilePositionOfLastTransactionSaved = stream.ReadVerifiedLong();
                var storedModelHash = stream.ReadGuid();
                if (storedModelHash != currentModelHash) {
                    LogInfo("   Datamodel and settings have changed.");
                    modelChanged = true;
                    //throw new Exception("Datamodel have changed, checksum does not match.");
                }
                var logFileSize = stream.ReadVerifiedLong();
                var fileId = stream.ReadGuid();
                if (fileId != walFileId) throw new Exception("Statefile does not belong to log file. It cannot be used. ");
                UpdateActivity(activityId, "Reading id registry", 5);
                _guids.ReadState(stream);
                UpdateActivity(activityId, "Reading addresses", 5);
                _addresses.ReadState(stream);
                UpdateActivity(activityId, "Reading segments", 5);
                _nodes.ReadState(stream, (d, p) => UpdateActivity(activityId, d, (int)(5 + p! * 0.03))); // 5-8%
                setStartupProgressEstimate(estimate(indexFileBytes + stream.Position));
                UpdateActivity(activityId, "Reading native models", 8); // 8%-10%
                setStartupProgressEstimate(estimate(indexFileBytes + stream.Position));
                _nativeModelStore.ReadState(stream);
                setStartupProgressEstimate(estimate(indexFileBytes + stream.Position));
                _relations.ReadState(stream, (d, p) => UpdateActivity(activityId, d, (int)(10 + p! * 0.05))); // 10-15%
                _definition.NodeTypeIndex.ReadState(stream);
                _noPrimitiveActionsInLogThatCanBeTruncated = stream.ReadLong();
                _noPrimitiveActionsInLog = stream.ReadLong();
                _definition.NodeTypeIndex.EmbeddedNodeCount = stream.ReadLong();
                _definition.NodeTypeIndex.MarkedDeletedNodeCount = stream.ReadInt();
                if (version != _stateFileVersionBeforeMirrors) _definition.NodeTypeIndex.Mirrors.ReadState(stream);
                persistedChainState = WALFile.ReadChainState(stream);
                // written as the very last bytes of the file; the cleanup above only verifies the
                // file end, this confirms the body parsed up to exactly that point
                if (stream.ReadGuid() != FileKeyUtility.StateFileCompletionMarker)
                    throw new Exception("State file does not end with the completion marker. ");
                var bytesPerSecond = stream.Length / (Math.Max(sw.ElapsedMilliseconds, 1) / 1000D); // a small state file reads in under 1ms

                setStartupProgressEstimate(estimate(indexFileBytes + stream.Position));
                LogInfo("   State file read in " + sw.ElapsedMilliseconds.To1000N() + "ms - " + bytesPerSecond.ToByteString() + "/s");
                UpdateActivity(activityId, "State file read", 100);
            } catch (Exception err) {
                // as above: a held file must not be reported as an unusable state file
                if (FileOpenRetry.IsSharingViolation(err)) throw;
                var errMsg = "Failed loading index states. " + err.Message; // try to continue with loading from log file
                throw new StateFileReadException(errMsg, err);
            }
        }
        _wal.EnsureTimestamps(stateFileTimestamp); // from statefile, making sure next written transaction is not less than state file

        if (stateEngine == null) { // an engine's positions are only made durable after the log they point into
            foreach (var kv in _nodes.EnumerateSegments_NotThreadsafe()) {
                if (kv.Value.AbsolutePosition + kv.Value.Length > walFileSize) throw new StateFileReadException("Some node segments point outside log file. ", null);
            }
        }

        // figuring out from where to read the log file to reach latest state, building on current read state

        long readLogFileFrom = stateFilePositionOfLastTransactionSaved;
        if (readLogFileFrom > walFileSize) {
            throw new Exception("   Warning: State file position beyond log file size. Cannot use state file. ");
        }
        var oldestPersistedIndexTimestamp = _index.GetOldestPersistedTimestamp();
        if (stateEngine != null) oldestPersistedIndexTimestamp = Math.Min(oldestPersistedIndexTimestamp, stateEngineTimestamp);
        if (stateFileTimestamp > oldestPersistedIndexTimestamp) {
            // what an index (or the state engine) behind the snapshot is missing lies before the snapshot's position,
            // and nothing records where its own position is in the log, so the replay starts at the beginning
            readLogFileFrom = 0;
            var behind = stateEngine != null && stateEngineTimestamp == oldestPersistedIndexTimestamp ? "The state store engine"
                : "Index \"" + _definition.GetAllIndexes().MinBy(i => i.PersistedTimestamp)!.FriendlyName + "\"";
            LogInfo("   " + behind + (oldestPersistedIndexTimestamp == 0 ? " is new or empty" : " is behind the state file")
                + ": reading the log from the beginning, passing over what the state and every index already hold. ");
        }
        // A transaction older than this is held by everything: the state stores take what is newer than the snapshot,
        // the state engine what is newer than its own position (part of the minimum above), the indexes what is at or
        // after the oldest index position. The reader passes over older ones without checksums or deserialization,
        // so starting at the beginning for one index behind costs reading the bytes, not parsing the whole log.
        var skipTransactionsOlderThan = Math.Min(oldestPersistedIndexTimestamp, stateFileTimestamp + 1);
        long skippedTransactions = 0;

        int transactionCount = 0;
        int actionCount = 0;
        var readingFrom = stateFileTimestamp > 0 ? "UTC " + new DateTime(stateFileTimestamp, DateTimeKind.Utc) : "the beginning.";
        int positionInPercentage = (int)Math.Round(readLogFileFrom * 100d / (walFileSize + 1d));
        long bytesToRead = walFileSize - readLogFileFrom;
        estimateTotalBytes = Math.Max(1, indexFileBytes + stateFileBytes + bytesToRead); // now that it is known what is left of the log
        LogInfo("Reading log file from " + positionInPercentage.ToString("0") + "% at " + readingFrom + " (" + bytesToRead.ToByteString() + " to read)");
        UpdateActivity(activityId, "Reading log file", 0);
        var lastProgress = 0D;
        var actionCountInTransaction = 0;
        long sizeOfCurrentTransaction;
        var lastBytesRead = 0D;
        Engines.BeginTransaction();
        var idValidator = new IdValidator(this, throwOnErrors); // validation below only runs for actions newer than the node store's position
        using (var logReader = _wal.ReadLog(readLogFileFrom, stateFileTimestamp, skipTransactionsOlderThan)) {
            LogInfo("   Log file size: " + logReader.FileSize.ToByteString());
            var noActionsNotCommittedInPersistedIndexes = 0;
            double progressBarFactor = 1 - readLogFileFrom / (double)logReader.FileSize;
            sw.Restart();
            // remainingOfTransaction: the share of the current transaction not yet applied
            void reportProgress(double remainingOfTransaction, string flags) {
                var estimatedByteProgressInTransaction = sizeOfCurrentTransaction * remainingOfTransaction;
                var readBytes = logReader.Position - estimatedByteProgressInTransaction;
                var totalBytes = logReader.FileSize;
                var remainingMs = readBytes > 0 ? (totalBytes - readBytes) * (sw.ElapsedMilliseconds / readBytes) : 0;
                var remaining = (remainingMs > 0 && sw.ElapsedMilliseconds > 10000) ? (" - " + TimeSpan.FromMilliseconds(remainingMs).ToTimeString()) : "";
                var estimatedTotalProgress = readBytes * 100D / totalBytes;
                var deltaBytes = readBytes - lastBytesRead;
                var deltaSeconds = sw.ElapsedMilliseconds - lastProgress;
                var bytesPerSecond = deltaBytes / (deltaSeconds / 1000D);
                lastProgress = (int)sw.ElapsedMilliseconds;
                var desc = "   - " + (int)estimatedTotalProgress + "% - " + readBytes.ToByteString() + " - " + bytesPerSecond.ToByteString() + "/s" + " - " + actionCount.To1000N() + " actions" + remaining;
                LogInfo(desc + flags, null, true);
                var progressBar = progressBarFactor > 0 ? Math.Clamp((int)((estimatedTotalProgress - positionInPercentage) / progressBarFactor), 0, 100) : 100;
                UpdateActivity(activityId, desc.Trim(), progressBar);
                // the time left is held back for the first ten seconds, as in the line above:
                // before then it is a guess that swings by a factor of two
                setStartupProgressEstimate(estimate(indexFileBytes + stateFileBytes + bytesToRead * progressBar / 100d), remaining.Length > 0 ? (int)remainingMs : 0);
                lastBytesRead = readBytes;
            }
            while (logReader.ReadNextTransaction(out var transaction, throwOnErrors, logError, out sizeOfCurrentTransaction)) {
                transactionCount++;
                actionCountInTransaction = 0;
                if (transaction.Timestamp < skipTransactionsOlderThan) { // read past with no actions, see above
                    if (++skippedTransactions % 100 == 0 && sw.ElapsedMilliseconds - lastProgress > 200) reportProgress(0, " - passing over");
                    _wal.EnsureTimestamps(transaction.Timestamp);
                    continue;
                }
                var isTransactionRelevantForStateStores = transaction.Timestamp > stateFileTimestamp;
                var isTransactionRelevantForStateEngine = stateEngine == null ? isTransactionRelevantForStateStores : transaction.Timestamp > stateEngineTimestamp;
                var isTransactionRelevantForIndexes = transaction.Timestamp >= oldestPersistedIndexTimestamp;
                foreach (var a in transaction.ExecutedActions) {
                    // only validate actions that are applied to the node store; older actions are already reflected
                    // in its state, so validating them again would produce false add/remove errors:
                    if (isTransactionRelevantForStateEngine && !idValidator.Validate(a, transaction.Timestamp)) continue;
                    try {
                        if (actionCount % 100 == 0 && (sw.ElapsedMilliseconds - lastProgress > 200)) {
                            reportProgress(1D - (double)actionCountInTransaction / transaction.ExecutedActions.Count,
                                (isTransactionRelevantForIndexes ? " - i" : "") + (isTransactionRelevantForStateStores ? " - m" : ""));
                        }
                        if (isTransactionRelevantForStateEngine) {
                            _guids.RegisterAction(a);
                            if (a is PrimitiveNodeAction na) {
                                _nodes.RegisterAction_NotThreadsafe(na);
                                _addresses.RegisterActionDuringStateLoad(na, throwOnErrors, logError);
                            } else if (a is PrimitiveRelationAction ra) {
                                _relations.RegisterActionIfPossible(ra); // Simple validation omits fetching nodes to check types etc, would be slow and cause multiple open stream problems
                            } else if (a is PrimitiveRelationReorderAction rra) {
                                _relations.RegisterActionIfPossible(rra);
                            } else throw new NotImplementedException();
                        }
                        if (isTransactionRelevantForStateStores) {
                            if (a is PrimitiveNodeAction na) _definition.NodeTypeIndex.RegisterActionDuringStateLoad(na, throwOnErrors, logError);
                            _nativeModelStore.RegisterActionDuringStateLoad(a, throwOnErrors, logError);
                        }
                        if (isTransactionRelevantForIndexes) {
                            noActionsNotCommittedInPersistedIndexes++;
                            _index.RegisterActionDuringStateLoad(transaction.Timestamp, a, throwOnErrors, logError);
                        }
                        if (isTransactionRelevantForStateStores) {
                            _noPrimitiveActionsSinceLastStateSnapshot++;
                            if (a.Operation == PrimitiveOperation.Remove) _noPrimitiveActionsInLogThatCanBeTruncated++;
                        }
                        actionCount++;
                        actionCountInTransaction++;
                    } catch (Exception err) {
                        if (throwOnErrors) {
                            throw new Exception("Error processing action in transaction at timestamp " + transaction.Timestamp + ". " + err.Message, err);
                        } else {
                            logError("Error processing action in transaction at timestamp " + transaction.Timestamp + ". ", err);
                        }
                    }
                }
                if (Engines.Any && noActionsNotCommittedInPersistedIndexes > 30000) {
                    // commits, makes durable and reopens the replay transaction of every engine
                    // that is behind this position, bounding replay work lost to a startup crash
                    Engines.CheckpointDuringReplay(transaction.Timestamp);
                    noActionsNotCommittedInPersistedIndexes = 0;
                }
                if (isTransactionRelevantForStateStores) {
                    _noTransactionsSinceLastStateSnapshot++;
                    // every action the log holds, the ones an invalid id passed over above included: the state file counted
                    // the log up to its timestamp, the replay the rest (an older transaction is in that count already)
                    _noPrimitiveActionsInLog += transaction.ExecutedActions.Count;
                }
                _wal.EnsureTimestamps(transaction.Timestamp);
            }
        }
        // indexes that only gathered the replayed actions build themselves now (the memory word
        // index builds its trie in one pass from the whole corpus), before the engines commit and
        // before anything reads or saves an index
        UpdateActivity(activityId, "Completing indexes", 100);
        setStartupProgressEstimate(99); // everything is read; what is left has no estimate of its own
        var swCompleteIndexes = Stopwatch.StartNew();
        _index.CompleteStateLoad(txt => LogInfo("   - completed " + txt));
        if (swCompleteIndexes.ElapsedMilliseconds >= 100) LogInfo("   Indexes completed in " + swCompleteIndexes.ElapsedMilliseconds.To1000N() + "ms. ");
        // Divergence check: an index claiming a timestamp newer than anything the log contains holds
        // transactions the durable log lost (e.g. a crash dropped a queued WAL batch after the indexes
        // had committed). Replay cannot repair that � the phantom entries would survive � and the
        // commit below would overwrite the too-new timestamp and mask the only evidence, so the check
        // must run here, on the first startup after the damage. _wal.LastTimestamp is at this point
        // max(state file, replayed transactions) = the newest timestamp the durable log covers.
        var lastLogTimestamp = _wal.LastTimestamp;
        string? aheadIndex = null;
        var aheadEngine = Engines.FindEngineAheadOfLog(lastLogTimestamp);
        if (aheadEngine != null) {
            aheadIndex = "The index engine \"" + aheadEngine.Name + "\"";
        } else {
            foreach (var indx in _definition.GetAllIndexes()) {
                if (indx.PersistedTimestamp > lastLogTimestamp) {
                    aheadIndex = "Index \"" + indx.FriendlyName + "\"";
                    break;
                }
            }
        }
        if (aheadIndex != null) {
            logError(aheadIndex + " contains transactions that are missing from the log file. "
                + "This indicates that acknowledged writes were lost in an earlier unclean shutdown. "
                + "All indexes will be reset and rebuilt from the log file. ");
            Engines.RollbackTransaction(); // the replay transaction cannot stay open across the reset and reload
            throw new StateFileReadException(aheadIndex + " is ahead of the log file (its timestamp is newer than the last log timestamp). ", null);
        }
        Engines.CommitTransaction(_wal.LastTimestamp);
        Engines.MakeDurable(_wal.LastTimestamp); // replay work must not stay pending until the first background flush
        // node segments are final here (state + replay, in write order), so the version-chain heads can be established
        _wal.SeedChainHeads(persistedChainState, _nodes.EnumerateSegments_NotThreadsafe(), msg => LogInfo(msg), logError);
        validateStateInfoIfDebug();
        foreach (var e in idValidator.GetErrors()) logError(e);
        if (modelChanged) {
            // the users, groups, collections and cultures as the datamodel has them now: which types they are may have
            // changed, and the state file holds them as the datamodel it was written with had them
            try {
                _nativeModelStore.Rebuild();
            } catch (Exception err) {
                throw new StateFileReadException("Failed making the users, groups, collections and cultures again from their nodes. " + err.Message, err);
            }
            LogInfo("   Users, groups, collections and cultures read again from their nodes, as the datamodel changed. ");
        } else {
            _nativeModelStore.ReadCollectionAccess(); // the state file holds the collections without the groups they name
        }
        if (actionCount > 0) LogInfo("   Read " + actionCount.To1000N() + " actions from log file in " + sw.ElapsedMilliseconds.To1000N() + "ms. ", null, false);
        else LogInfo("   No actions read from log file.", null, true);
        if (skippedTransactions > 0) LogInfo("   Passed over " + skippedTransactions.To1000N() + " transactions the state and every index already held. ");
        if (stateFileTimestamp > 0) { // persist indexes that are new and never persisted
            foreach (var indx in _definition.GetAllIndexes()) {
                if (indx.PersistedTimestamp == 0) { // this indicates a new index, so persist it
                    LogInfo("Persisting new index \"" + indx.FriendlyName + "\" ");
                    indx.SaveStateForMemoryIndexes(_wal.LastTimestamp, _wal.FileId);
                }
            }
        }

        LogInfo(_noPrimitiveActionsInLog.To1000N() + " actions in log file. ");
        LogInfo(_noPrimitiveActionsInLogThatCanBeTruncated.To1000N() + " actions redundant in log file. ");
        LogInfo(_nodes.Count.To1000N() + " nodes in total");
        LogInfo(_definition.NodeTypeIndex.RevisionCount.To1000N() + " revisions, " + _definition.NodeTypeIndex.EmbeddedNodeCount.To1000N() + " embedded nodes, "
            + _definition.NodeTypeIndex.MarkedDeletedNodeCount.To1000N() + " nodes marked deleted");
        LogInfo(_relations.TotalCount().To1000N() + " relations in total");
        LogInfo(_nativeModelStore.CountUsers.To1000N() + " system users");
        LogInfo(_nativeModelStore.CountUserGroups.To1000N() + " user groups");
        LogInfo(_nativeModelStore.CountCultures.To1000N() + " cultures");
        LogInfo(_nativeModelStore.CountCollections.To1000N() + " collections");
    }
    void validateStateInfoIfDebug() {
        return;
        //#if DEBUG
        //        // temporary code, to be deleted later on;
        //        // testing indexes
        //        foreach (var n in _nodes.Snapshot()) {
        //            var uid = n.nodeId;
        //            var node = _nodes.Get(uid);
        //            if (_definition.GetTypeOfNode(uid) != node.NodeType) {
        //                throw new Exception("Node type mismatch. ");
        //            }
        //            if (_guids.GetId(node.Id) != uid) {
        //                throw new Exception("Guid mismatch. ");
        //            }
        //            if (_guids.GetGuid(uid) != node.Id) {
        //                throw new Exception("Guid mismatch. ");
        //            }
        //        }

        //        // validating all relations, to ensure that all nodes exists, this step is not needed for normal operation, but is needed for recovery
        //        foreach (var r in _definition.Relations.Values) {
        //            foreach (var v in r.Values) {
        //                if (!_nodes.Contains(v.Target)) {
        //                    throw new Exception("Relation to node ID : " + v + " refers to a non-existing node. RelationID " + r.Id);
        //                    // r.DeleteIfReferenced(id); // fix
        //                }
        //                if (!_nodes.Contains(v.Source)) {
        //                    throw new Exception("Relation to node ID : " + v + " refers to a non-existing node. RelationID " + r.Id);
        //                    // r.DeleteIfReferenced(id); // fix
        //                }
        //            }
        //        }
        //#endif
    }
}

class IdValidator(DataStoreLocal store, bool throwOnErrors) {
    // simple validator to check that node ids are not added or removed multiple times, against the node store as it is replayed
    int maxErrorCount = 256;
    int errorCount = 0;
    public List<string> errors = [];
    public IEnumerable<string> GetErrors() {
        if (maxErrorCount <= errorCount) {
            yield return errorCount + " ID errors found! Listing first " + maxErrorCount + ":";
        }
        foreach (var e in errors) {
            yield return e;
        }
    }
    string typeName(PrimitiveNodeAction pna) => store._definition.NodeTypes.TryGetValue(pna.Node.NodeType, out var t) ? t.Model.FullName : "Unknown type: " + pna.Node.NodeType;
    string date(long timestamp) => new DateTime(timestamp, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss.fff") + " UTC";
    public bool Validate(PrimitiveActionBase a, long timestamp) {
        if (a is PrimitiveNodeAction pna) {
            var exists = store._nodes.Contains(pna.Node.__Id);
            if (pna.Operation == PrimitiveOperation.Add && exists) {
                errorCount++;
                if (errorCount < maxErrorCount) errors.Add("Node " + pna.Node.__Id + " (" + typeName(pna) + ") added twice at " + date(timestamp));
                if (throwOnErrors) throw new Exception(errors.First());
                return false;
            } else if (pna.Operation == PrimitiveOperation.Remove && !exists) {
                errorCount++;
                if (errorCount < maxErrorCount) errors.Add("Node " + pna.Node.__Id + " (" + typeName(pna) + ") removed twice at " + date(timestamp));
                if (throwOnErrors) throw new Exception(errors.First());
                return false;
            }
        }
        return true;
    }
}