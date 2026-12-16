using System.Collections.Concurrent;
using Relatude.DB.Common;
using Relatude.DB.DataStores.Files;
using Relatude.DB.DataStores.History;
using Relatude.DB.DataStores.Stores;
using Relatude.DB.IO;
using Relatude.DB.Tasks;

namespace Relatude.DB.DataStores;

/// <summary>What a database encrypts of what it stores, as it is now and as its settings say it should be.</summary>
public sealed class EncryptionStatus {
    public bool HasKey { get; init; }
    public bool EncryptLog { get; init; }
    public bool EncryptBackups { get; init; }
    public bool EncryptFiles { get; init; }
    /// <summary>Whether the log file in use is encrypted.</summary>
    public bool LogEncrypted { get; init; }
    /// <summary>Whether the log file is encrypted with a key used before, not the one in use.</summary>
    public bool LogUsesOldKey { get; init; }
    /// <summary>Whether there is a secondary log, and whether it is encrypted.</summary>
    public bool HasSecondaryLog { get; init; }
    public bool SecondaryLogEncrypted { get; init; }
    /// <summary>True when the log, or the secondary log, is not kept as the settings say: the job encrypt-log converts it.</summary>
    public bool LogNeedsConversion { get; init; }
    /// <summary>The file stores that cannot encrypt their files (SingleFile stores), by id.</summary>
    public Guid[] FileStoresNotEncrypting { get; init; } = [];
}

// Encryption at rest (see EncryptionSettings): the keys, how the log and its copies are kept, the file stores'
// part, and the two jobs that bring what is stored in line with the settings.
public sealed partial class DataStoreLocal : IDataStore {
    StorageKeys _storageKeys = StorageKeys.None;
    // the ciphers of the encrypted log files the history reads besides the one in use, by file id
    readonly ConcurrentDictionary<Guid, LogCipher> _logCiphers = new();

    bool encryptLog => _settings.Encryption?.EncryptLog ?? false;
    bool encryptBackups => _settings.Encryption?.EncryptBackups ?? false;
    bool encryptFiles => _settings.Encryption?.EncryptFiles ?? false;
    /// <summary>How the database's own log files are read, and how a new one is made.</summary>
    LogEncryption logEncryption => new(_storageKeys, encryptLog);

    // from the constructor, before anything is opened: a switch that is on with no key stops the database here
    void initEncryption() {
        if (EncryptionSettings.ProblemOf(_settings.Encryption) is { } problem) throw new Exception(problem);
        _storageKeys = EncryptionSettings.KeysOf(_settings.Encryption);
    }
    // every MultiFile store reads with the database's keys, and writes new files as the switch says
    void applyFileEncryption() {
        foreach (var store in allFileStores()) {
            if (store is MultiFileStore multi) multi.SetEncryption(_storageKeys, encryptFiles);
        }
    }
    IEnumerable<IFileStore> allFileStores() => _fileStores.Values.Append(_implicitFileStore).Distinct();

    /// <summary>How a copy of the log is kept, from what was asked for and the database's settings.</summary>
    LogEncryption copyTarget(LogCopyEncryption? asked) {
        switch (asked?.Mode ?? LogCopyMode.AsLog) {
            case LogCopyMode.AsBackups: return new(_storageKeys, encryptBackups);
            case LogCopyMode.Plain: return new(_storageKeys, false);
            case LogCopyMode.Encrypted:
                if (asked!.Key != null) return new LogEncryption(_storageKeys, false).WithKey(asked.Key);
                if (!_storageKeys.HasKey) throw new Exception("The copy cannot be encrypted: the database has no encryption key (Encryption.Key in its settings), and none was given. ");
                return new(_storageKeys, true);
            default: return logEncryption;
        }
    }

    /// <summary>The cipher of a log file the history reads, null for a plain one. Kept by the file's id.</summary>
    internal LogCipher? LogCipherOf(IHistoryLogFile file, long formatVersion, Guid fileId) {
        if (!WALFile.IsEncrypted(formatVersion)) return null;
        // the secondary log is the same file id under the same key, so the cipher of the log in use reads it too
        if (_wal?.Cipher is { } inUse && inUse.FileId == fileId) return inUse;
        return _logCiphers.GetOrAdd(fileId, id => LogCipher.Find(_storageKeys, id, file.Length(), file.Read));
    }

    public EncryptionStatus GetEncryptionStatus() {
        var info = new DataStoreInfo();
        try { _wal?.AddInfo(info); } catch { }
        var cipher = _wal?.Cipher;
        var oldKey = cipher != null && _storageKeys.Key != null && !cipher.Key.AsSpan().SequenceEqual(_storageKeys.Key);
        var hasSecondary = _wal?.HasSecondaryStream ?? false;
        return new EncryptionStatus {
            HasKey = _storageKeys.HasKey,
            EncryptLog = encryptLog,
            EncryptBackups = encryptBackups,
            EncryptFiles = encryptFiles,
            LogEncrypted = info.LogEncrypted,
            LogUsesOldKey = oldKey,
            HasSecondaryLog = hasSecondary,
            SecondaryLogEncrypted = info.SecondaryLogEncrypted,
            LogNeedsConversion = info.LogEncrypted != encryptLog || (encryptLog && oldKey) || (hasSecondary && info.SecondaryLogEncrypted != encryptLog),
            FileStoresNotEncrypting = encryptFiles ? [.. allFileStores().Where(s => s is not MultiFileStore).Select(s => s.Id)] : [],
        };
    }
    // said once at open: a log is opened as it is, whatever the switch says, and the job brings it in line
    void warnIfLogIsNotKeptAsSet() {
        var status = GetEncryptionStatus();
        if (status.LogNeedsConversion) {
            LogWarning("The log file is " + (status.LogEncrypted ? "encrypted" : "not encrypted") + " while the settings say it should "
                + (status.EncryptLog ? (status.LogUsesOldKey ? "be encrypted with the key in use" : "be") : "not be")
                + ". It is used as it is. Run the job encrypt-log to convert it; new log files are made as the settings say. ");
        }
        if (status.FileStoresNotEncrypting.Length > 0) {
            LogWarning("Uploaded files are set to be encrypted, but " + status.FileStoresNotEncrypting.Length
                + " file store(s) keep all files in one file (SingleFile) and encrypt nothing. Rewrite their files into a MultiFile store. ");
        }
    }

    /// <summary>
    /// Brings the log file, and the secondary log, in line with the settings: encrypted with the key in use, or
    /// plain. The log is converted into a new file with the same file id and every byte at the same place, so the
    /// state and the indexes stay as they are, and swapped in; the old file is deleted. The database stays in use:
    /// most of the log is converted with no lock held, the rest and the swap under the write lock.
    /// A log of a format before 1002 cannot be converted as it is, and is truncated instead.
    /// </summary>
    public string ConvertLogEncryption(Action<string, int>? progress = null) {
        validateDatabaseState();
        var want = encryptLog;
        var said = new List<string>();
        var truncateInstead = false;
        lock (_isRewritingOrCopyingLock) {
            if (_isRewritingOrCopying) throw new Exception("A store rewrite or copy is in progress. Try again when it is done. ");
            _isRewritingOrCopying = true;
        }
        var activityId = RegisterActvity(DataStoreActivityCategory.Rewriting, want ? "Encrypting the log file" : "Decrypting the log file", 0);
        try {
            if (RevertWindowIsActive) throw new Exception("The log cannot be converted while a revert window is active. Commit or roll back the revert window first. ");
            var target = logEncryption;
            var source = _wal.Cipher;
            var (version, destCipher) = (0L, (LogCipher?)null);
            try {
                (version, destCipher) = LogCopy.TargetOf(_wal.FormatVersion, source, _wal.FileId, target);
            } catch (NotSupportedException) {
                truncateInstead = true;
            }
            if (!truncateInstead && !ReferenceEquals(source, destCipher)) {
                convertPrimaryLog(version, destCipher, activityId, progress);
                said.Add("The log file is now " + (want ? "encrypted" : "plain") + ".");
            } else if (!truncateInstead) {
                said.Add("The log file is " + (want ? "encrypted" : "plain") + " already.");
            }
            if (!truncateInstead) {
                _lock.EnterWriteLock();
                try {
                    FlushToDisk(true, activityId);
                    var changed = _wal.ConvertSecondary(target, this, activityId);
                    if (changed != null) said.Add(changed);
                } finally {
                    _lock.ExitWriteLock();
                }
            }
        } finally {
            DeRegisterActivity(activityId);
            lock (_isRewritingOrCopyingLock) _isRewritingOrCopying = false;
        }
        if (truncateInstead) {
            // an older format lays its transactions out otherwise; a rewrite writes the format in use, as the settings say
            RewriteTaskRunner.Run(this, new RewriteTask { HotSwapToNewFile = true, DeleteOldDbFilesAfterHotSwap = true, NewLogFileKey = null, IO = _io, Truncate = true });
            Maintenance(MaintenanceAction.ResetSecondaryLogFile);
            said.Add("The log file was of an older format and was truncated, which wrote it " + (want ? "encrypted" : "plain") + ". The old file is deleted and the secondary log made again from it.");
        }
        var result = string.Join(" ", said);
        LogInfo(result);
        return result;
    }
    void convertPrimaryLog(long version, LogCipher? destCipher, long activityId, Action<string, int>? progress) {
        var text = destCipher != null ? "Encrypting the log file" : "Decrypting the log file";
        void report(int percent) {
            UpdateActivity(activityId, text, percent);
            progress?.Invoke(text, percent);
        }
        FlushToDisk(true, activityId);
        WALFile.CopyPoint point;
        _lock.EnterWriteLock();
        try {
            point = _wal.BeginCopy();
        } finally {
            _lock.ExitWriteLock();
        }
        var oldKey = _wal.FileKey;
        var newKey = FileKeyUtility.WAL_NextFileKey(_io);
        // flagged like a rewrite: a file left half written by a crash is deleted at the next start, never opened
        LogRewriter.CreateFlagFileToIndicateLogRewriterInprogress(_io, newKey);
        IAppendStream? dest = null;
        var swapped = false;
        try {
            _io.DeleteFileIfItExists(newKey);
            dest = _io.OpenAppend(newKey);
            // all the log holds now, with no lock held: it only grows meanwhile
            _wal.CopyRange(point, 0, point.Length, dest, version, destCipher, percent => report(percent * 9 / 10));
            _lock.EnterWriteLock();
            try {
                validateDatabaseState();
                var end = _wal.BeginCopy(); // what was written meanwhile, and nothing more commits under the lock
                if (!ReferenceEquals(end.Stream, point.Stream)) throw new Exception("The log file was replaced while it was converted. ");
                if (end.Length > point.Length) _wal.CopyRange(end, point.Length, end.Length, dest, version, destCipher);
                dest.Flush(true);
                dest.Dispose();
                dest = null;
                if (_io.GetFileSizeOrZeroIfUnknown(newKey) != end.Length) throw new Exception("The converted log file is not as long as the log. ");
                try {
                    // the flag goes while the lock is held, before anything is written to the new file (see rewriteStore)
                    LogRewriter.DeleteFlagFileToIndicateLogRewriterStart(_io, newKey);
                    _wal.ReplaceDataFile(newKey, _wal.LastTimestamp); // same file id, same positions: the state and the indexes stay true
                    swapped = true;
                    _io.DeleteFileIfItExists(oldKey); // what the conversion was for; the history reads the new file from here on
                } catch (Exception err) {
                    throw createCriticalErrorAndSetDbToErrorState("Error swapping in the converted log file. ", err);
                }
            } finally {
                _lock.ExitWriteLock();
            }
            report(100);
        } catch {
            if (!swapped) {
                try { dest?.Dispose(); } catch { }
                try { _io.DeleteFileIfItExists(newKey); } catch { }
                try { if (LogRewriter.LogRewriterAlreadyInprogress(_io)) LogRewriter.DeleteFlagFileToIndicateLogRewriterStart(_io, newKey); } catch { }
            }
            throw;
        } finally {
            if (!swapped && !ReferenceEquals(destCipher, _wal.Cipher)) destCipher?.Dispose();
        }
    }

    /// <summary>
    /// Brings the files already stored in line with the settings: every file in a MultiFile store that is not kept
    /// as the store now writes files - plain while files are to be encrypted, or the other way - is written again
    /// and its file values pointed at the copy. The old copies are left for the unreferenced file cleanup.
    /// </summary>
    public async Task<string> ConvertFileEncryptionAsync(Action<string, int>? progress = null, CancellationToken cancellationToken = default) {
        validateDatabaseState();
        var stores = allFileStores().OfType<MultiFileStore>().ToArray();
        long rewritten = 0, failed = 0, found = 0;
        for (var i = 0; i < stores.Length; i++) {
            var index = i;
            var result = await rewriteFilesAsync(stores[i].Id, stores[i].Id,
                (text, percent) => progress?.Invoke(text, (index * 100 + percent) / stores.Length), cancellationToken);
            rewritten += result.ValuesRewritten;
            failed += result.FailedCount;
            found += result.ValuesFound;
        }
        var skipped = allFileStores().Count(s => s is not MultiFileStore);
        return rewritten.To1000N() + " of " + found.To1000N() + " file value(s) were written again " + (encryptFiles ? "encrypted" : "plain")
            + (failed > 0 ? ", " + failed.To1000N() + " failed" : "") + "."
            + (skipped > 0 && encryptFiles ? " " + skipped + " SingleFile store(s) were left as they are: they encrypt nothing." : "")
            + " The old copies go with the next delete-unreferenced-files.";
    }
}
