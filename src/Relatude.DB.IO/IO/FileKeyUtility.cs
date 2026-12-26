using Relatude.DB.Common;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.IO;
/// <summary>
/// A common utility class for generating file keys and making sure naming is consistent and that the different stores do have conflicting names.
/// A file key is a string array: each element is a folder name and the last element is the file name.
/// The first part of the file name, separated by a dot, denotes the store type.
/// The last part, separated by a dot, (file extension) denotes the file type:
///     .bin = binary file
///     .txt = text file
///     .bkup = backup file
///
/// The middle part, separated by dots, is used for numbering or date/time stamps etc depending on the store
/// The '-' char is special and reserved for delimiting date/time parts.
/// The prefix can be used to separate different database instances in the same storage location.
///
/// Files are grouped in a set of well known folders below the storage root:
///     data/   = the database log files (primary and secondary)
///     state/  = everything rebuildable from the log: state snapshot, memory index states, mapper dll, persisted queue
///     backup/ = backup files
///     logs/   = the logger files, one folder per log (logs/{key}/), and the critical error log
/// The folder names are plain (no prefix); the instance prefix stays on the file name inside them,
/// so several instances can still share one storage location. The prefixed indexes folder and the
/// multi file store folder are unchanged.
///
/// Wildcard patterns are file keys with wildcards in their segments, matched segment by segment
/// (<see cref="FileKeyExtensions.MatchesPattern"/>). Listings (<see cref="FileMeta.Key"/>) carry
/// the joined ('/'-separated) form of a key.
/// </summary>
public static class FileKeyUtility {

    public const string DataFolderName = "data";
    public const string StateFolderName = "state";
    public const string BackupFolderName = "backup";
    public const string LogFolderName = "logs";
    /// <summary>The log folder of the builds from 23 August to 6 October 2026, which kept the files of every log
    /// directly in it: log/log.{key}.... A log store moves them into the folder of their log, logs/{key}/,
    /// before it opens the log (see Relatude.DB.Logging.LegacyLogFiles).</summary>
    public const string LegacyLogFolderName = "log";
    /// <summary>
    /// The folder the datamodel editor keeps its files in: the draft model being edited, and the
    /// history of every model that has been active (see the Datamodel_* methods below).
    /// </summary>
    public const string DatamodelsFolderName = "datamodels";
    public const string GraphQLFolderName = "graphql";
    /// <summary>The folder below the default database's storage root holding one folder of model files per
    /// runtime types source that names no path of its own. Read from disk by the datamodel source loader,
    /// not through the provider, so it is not a system folder.</summary>
    public const string ModelSourcesFolderName = "modelsources";
    /// <summary>The folder below a database's storage root for what is changed in the admin UI on top of
    /// what the application says: its datamodel overrides (datamodel.overrides.json), and - in the default
    /// database's - relatude.db.overrides.json, the settings changed there.</summary>
    public const string OverridesFolderName = "overrides";
    /// <summary>The folder the server keeps its installation id in - the random part of the key Relatude
    /// Services knows the installation by - below the storage root of the default database.</summary>
    public const string InstallationFolderName = "installation";
    /// <summary>The folder the file conversion engine caches its converted files in. Not a system
    /// folder: like the index and file store folders it owns its content and is not listed by
    /// <see cref="IIOProvider.GetFiles()"/>.</summary>
    public const string ConvertedFolderName = "converted";
    /// <summary>The folder uploads are written into while they are still arriving; a file is moved
    /// onto its real key only once every byte of it is there. Leading dot so it cannot collide with
    /// a folder of the website project, which the admin UI uploads into as well.</summary>
    public const string UploadFolderName = ".uploads";
    public static readonly string[] SystemFolderNames = [DataFolderName, StateFolderName, BackupFolderName, LogFolderName, DatamodelsFolderName, GraphQLFolderName, OverridesFolderName, InstallationFolderName];

    /// <summary>
    /// The folders below the storage root holding data that exists nowhere else: the database log
    /// files and the multi file store. Everything else under the root is either a copy of these
    /// (backup) or derived from them and rebuilt on demand (state, indexes, converted, log), so
    /// only these two cannot be regenerated once they are gone.
    /// </summary>
    public static readonly string[] PrimaryDataFolderNames = [DataFolderName, multiFileStoreFolderPattern];

    /// <summary>Whether the folder at this relative path is a primary data folder or sits below
    /// one; see <see cref="PrimaryDataFolderNames"/>. The path is relative to the storage root.</summary>
    public static bool IsPrimaryDataFolder(string relpath) {
        var key = relpath.SplitKey();
        return key.Length > 0 && PrimaryDataFolderNames.Contains(key[0], StringComparer.OrdinalIgnoreCase);
    }

    static readonly HashSet<string> storeNames = ["db", "files", "index", "ai", "log", "mapper", "queue"]; // starting with these are reserved
    // patterns are file keys with wildcards in their segments, matched segment by segment
    static readonly string[] walSecondaryFilePattern = [DataFolderName, "secondary.bin"];
    static readonly string[] walFilePattern = [DataFolderName, "db.*.bin"];
    static readonly string[] walFileBackupPattern = [BackupFolderName, "db.*.bkup"];
    static readonly string[] walFileBackupPatternKeepForever = [BackupFolderName, "db.bkup.keep.*.bkup"];

    const string multiFileStoreFolderPattern = "files";
    static readonly string[] fileStorePattern = ["files.*.bin"];
    static readonly string[] fileStoreBackupPattern = [BackupFolderName, "files.*.bkup"];
    static readonly string[] fileStoreBackupPatternKeepForever = [BackupFolderName, "files.bkup.keep.*.bkup"];

    const string dateTimeTemplate = "yyyy-MM-dd-HH-mm-ss";
    const string dateOnlyTemplate = "yyyy-MM-dd";
    // State snapshots and index states are numbered like the log files (state.00000001.bin,
    // index.[id].00000001.bin): every save writes a NEW numbered file ending with the completion
    // marker, and the older files are deleted only after the new one is complete, so a shutdown
    // mid-write cannot lose the last good state. Numbered names rather than write-and-rename,
    // because some IO providers cannot rename files. The unnumbered legacy name below was written
    // by older versions; legacy files are not read but deleted at open (the store then rebuilds
    // from the log and saves fresh numbered files).
    static readonly string[] stateFileLegacyPattern = [StateFolderName, "state.bin"];
    static readonly string[] stateFilePattern = [StateFolderName, "state.*.bin"];
    static readonly string[] indexFilePattern = [StateFolderName, "index.*.bin"]; // matches numbered and legacy index state files

    // the ai cache lives in the indexes folder; that folder is already prefixed, so like the index
    // engine files below it the file name itself carries no prefix
    const string indexStoreFolderPattern = "indexes";
    static readonly string[] aiCacheNativeFilePattern = [indexStoreFolderPattern, "native.embedding.cache.bin"];

    static readonly string[] mapperDllFilePattern = [StateFolderName, "mapper.*.dll"];

    // Every log keeps its files in a folder of its own below the log folder, named after its key:
    // log/{key}/log.{key}.{interval}.{date}.bin, the .txt copies beside them, log.{key}.statistics.bin
    // and its .bkup. The folder name is the key lowercased - keys are compared without case, and one
    // key must name one folder on case sensitive storage too. The file names still carry the key, so a
    // file taken out of its folder still says whose it is.
    static readonly string[] loggerAllFilePattern = [LogFolderName, "*", "log.*"];
    const string loggerNamePrefix = "log"; // the first part of every file name of a log
    const string loggerFilePartDelim = ".";
    const string loggerStatisticsSuffix = "statistics";
    const string loggerBinaryExt = ".bin";
    const string loggerTextExt = ".txt";
    const string loggerBkUpExt = ".bkup";
    // A log's definition as json (see LogSettings.Save): {key}.json. The server keeps the definitions
    // of a database's custom logs in Relatude.Settings/[short name]/logs/ and, for the ones changed in
    // the admin UI, in overrides/logs/ on the database's storage; kept with the log's files instead,
    // they are {key}.json in the log folder, beside the folder of the log's data - so deleting a log's
    // data never takes its definition along.
    const string loggerDefinitionExt = ".json";
    static readonly string[] loggerDefinitionFilePattern = [LogFolderName, "*" + loggerDefinitionExt];

    static readonly string[] criticalErrorLogFilePattern = [LogFolderName, "critical.error.txt"];
    static readonly string[] autoRecoveryProcessRestartsFilePattern = [LogFolderName, "auto-recovery.process-restarts.txt"];
    static readonly string[] processJournalFilePattern = [LogFolderName, "process.journal.txt"];
    // beside the log it asks for, so every process that could hold that log sees it
    static readonly string[] handoverRequestFilePattern = [DataFolderName, "handover.request.txt"];

    const string queueFileName = "queue";
    static readonly string[] queueFileKeyPattern = [StateFolderName, "queue.*"];

    // Where the last revert window's start is noted; see RevertMark. Beside the state snapshot
    // because that is what it is about, but deliberately not matched by any state pattern above:
    // clearing the state must not forget where somebody marked a point worth returning to.
    static readonly string[] revertMarkFileKey = [StateFolderName, "revert.txt"];

    // What the scheduler remembers between two opens: when each schedule last came due and the recent
    // runs of the jobs. Not matched by the state patterns either, for the same reason - a cleared
    // state would otherwise make every daily schedule wait a day, and empty the history.
    static readonly string[] schedulerStateFileKey = [StateFolderName, "schedules.json"];

    // The datamodel editor's files. The draft is the one model being edited (one per database);
    // history files are timestamped copies of every model that has been active, newest last.
    static readonly string[] datamodelDraftFileKey = [DatamodelsFolderName, "datamodel.draft.json"];
    static readonly string[] datamodelHistoryFilePattern = [DatamodelsFolderName, "datamodel.*.json"];
    // the datamodel overrides made on this installation (see Datamodel.Overrides), in the overrides folder
    // with the other things changed in the admin UI
    static readonly string[] datamodelOverridesFileKey = [OverridesFolderName, "datamodel.overrides.json"];

    /// <summary>The key a pattern describes, with the wildcard in its file name filled in.</summary>
    static string[] fill(string[] pattern, string value) => [.. pattern[..^1], pattern[^1].Replace("*", value)];

    // Storage names of the persisted index engines. These live on the local disk below
    // IndexStoreFolderKey and carry no prefix of their own: that folder is already prefixed, and
    // each engine owns one subfolder below it, which is what lets several engines share one index
    // folder (e.g. values in nativekv, text in textindex). Renaming any of them orphans existing
    // index data, so the engine rebuilds from the log on the next open.
    const string indexEngineNativeKvFolder = "nativekv";
    const string indexEngineNativeKvFile = "nativekv.db";
    const string indexEngineFacetSetsFile = "facetsets.bin";
    const string indexEngineRebuildFlagSuffix = ".rebuild";
    const string indexEngineCorruptCopySuffix = ".corrupt";
    const string indexEngineTextIndexFolder = "textindex";
    const string indexEngineTextIndexWalIdFile = "engine.walid";
    const string indexEngineVectorIndexFolder = "vectorindex";
    const string binaryExtension = ".bin";
    const string tempExtension = ".tmp";

    public static string MultiFileStoreFolderKey => multiFileStoreFolderPattern;

    /// <summary>
    /// Hardcoded marker written as the very last 16 bytes of every numbered state and index state
    /// file. It is the last thing written, so a numbered file that does not end with it was
    /// interrupted mid-write and is deleted at the next store open, which then falls back to the
    /// previous complete file (older files are only deleted once a new file is complete).
    /// </summary>
    public static readonly Guid StateFileCompletionMarker = new("f3a97d2c-51b6-4b8e-9d04-7e2c8a61b5f9");
    /// <summary>Whether the file ends with <see cref="StateFileCompletionMarker"/>, i.e. was completely written.</summary>
    public static bool EndsWithStateFileCompletionMarker(IIOProvider io, string[] fileKey) {
        var size = io.GetFileSizeOrZeroIfUnknown(fileKey);
        if (size < 16) return false;
        using var stream = io.OpenRead(fileKey, size - 16);
        return stream.ReadGuid() == StateFileCompletionMarker;
    }
    /// <summary>The number part of a numbered file name: digits only, between the last two dots.</summary>
    static bool hasNumberedFileName(string[] key, int nameParts) {
        var parts = key.FileName().Split('.');
        if (parts.Length != nameParts) return false;
        var number = parts[^2];
        return number.Length > 0 && number.All(char.IsAsciiDigit);
    }

    /// <summary>The unnumbered state snapshot written by older versions. Not read anymore: it is
    /// deleted at open, and the store rebuilds from the log and saves fresh numbered files.</summary>
    public static string[] State_LegacyFileKey => stateFileLegacyPattern;
    /// <summary>What the indexes were made by, and for which cultures (DataStoreLocal's index record). Not a state or index
    /// file by its name, so a reset of those keeps it.</summary>
    public static string[] State_IndexRecordFileKey => [StateFolderName, "indexrecord.json"];
    public static string[] State_GetFileKey(int n) => fill(stateFilePattern, n.ToString("00000000"));
    public static bool State_IsNumberedFileKey(string[] key) => key.MatchesPattern(stateFilePattern) && hasNumberedFileName(key, 3);
    /// <summary>Whether the key names a state snapshot file, numbered or legacy.</summary>
    public static bool State_IsStateFileKey(string[] key) => key.IsSameKey(stateFileLegacyPattern) || State_IsNumberedFileKey(key);
    public static string[][] State_GetNumberedFileKeys(IIOProvider io) => [.. io.Search(stateFilePattern).Where(k => hasNumberedFileName(k, 3))];
    /// <summary>What every state snapshot file takes, numbered or legacy, from one listing of the state folder.</summary>
    public static long State_SizeOfAllFiles(IIOProvider io) => io.GetFiles([StateFolderName]).Where(f => State_IsStateFileKey(f.KeyOf())).Sum(f => f.Size);
    /// <summary>All state snapshot files, oldest first: the legacy unnumbered file (if present), then the numbered files.</summary>
    public static string[][] State_GetAllFileKeys(IIOProvider io) {
        List<string[]> keys = [];
        if (io.Exists(stateFileLegacyPattern)) keys.Add(stateFileLegacyPattern);
        keys.AddRange(State_GetNumberedFileKeys(io));
        return [.. keys];
    }
    public static string[]? State_GetNewestFileKey(IIOProvider io) => State_GetNumberedFileKeys(io).LastOrDefault();
    public static string[] State_NextFileKey(IIOProvider io) => State_NextFileKey(State_GetAllFileKeys(io));
    public static string[] State_NextFileKey(string[][] existingKeys) {
        var lastNumbered = existingKeys.LastOrDefault(State_IsNumberedFileKey);
        return lastNumbered == null ? State_GetFileKey(1) : nextFileKey(lastNumbered, State_GetFileKey);
    }
    public static void State_DeleteAll(IIOProvider io) {
        foreach (var key in State_GetAllFileKeys(io)) io.DeleteFileIfItExists(key);
    }
    /// <param name="cacheProvider"></param>
    /// <param name="owner">The database the file is kept for when its folder is shared with other
    /// databases (see <see cref="GetServiceCacheFileKey"/>); null in a database's own folder.</param>
    public static string[]? GetAiCacheFileKey(AIProviderCacheType? cacheProvider, string? owner = null) {
        if (cacheProvider == null) return null;
        return cacheProvider.Value switch {
            AIProviderCacheType.None => null,
            AIProviderCacheType.Native => owner == null ? aiCacheNativeFilePattern : [indexStoreFolderPattern, "native.embedding." + owner + ".cache.bin"],
            AIProviderCacheType.Memory => null,
            _ => throw new NotImplementedException(),
        };
    }
    /// <summary>
    /// The Native KV file a service's answers are kept in on this machine (imaging, filetotext,
    /// translation), beside the AI embedding cache in the indexes folder.
    /// <para><paramref name="owner"/> names the database in the file name when the folder is shared by
    /// several - a database without disk storage keeps its local files in the server's data folder,
    /// like every other such database - because a Native KV file is held by one at a time.</para>
    /// </summary>
    public static string[] GetServiceCacheFileKey(string service, string? owner = null)
        => [indexStoreFolderPattern, "native." + service + (owner == null ? "" : "." + owner) + ".cache.bin"];
    /// <summary>The folder the files a service made are kept in on this machine (voice), beside the answer caches and named by the database as they are.</summary>
    public static string[] GetServiceFileCacheFolderKey(string service, string? owner = null)
        => [indexStoreFolderPattern, service + (owner == null ? "" : "." + owner) + serviceFileCacheFolderSuffix];
    const string serviceFileCacheFolderSuffix = ".cache";
    public static string IndexStoreFolderKey => indexStoreFolderPattern;

    public static string[] CriticalErrorLogFileKey => criticalErrorLogFilePattern;
    public static string[] AutoRecoveryProcessRestartsFileKey => autoRecoveryProcessRestartsFilePattern;
    /// <summary>Where every process that opens the database notes when it opened, was told to stop and closed.</summary>
    public static string[] ProcessJournalFileKey => processJournalFilePattern;
    /// <summary>Where a process that finds the database held asks the process holding it to let go.</summary>
    public static string[] HandoverRequestFileKey => handoverRequestFilePattern;

    public static DateOnly SystemLog_GetFileDateTimeFromFileKey(string[] fileKey) {
        var parts = fileKey.FileName().Split('.');
        var dtSection = parts[^2];
        return DateOnly.ParseExact(dtSection, dateOnlyTemplate, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The unnumbered index state file written by older versions. Not read anymore: it is
    /// deleted at open, and the index rebuilds from the log. An index id never contains a dot
    /// (guid + optional culture/sub key, '_'-separated), which is what keeps the numbered and
    /// legacy names distinguishable.</summary>
    public static string[] Index_GetLegacyFileKey(string indexId) => fill(indexFilePattern, indexId);
    public static string[] Index_GetFileKey(string indexId, int n) => fill(indexFilePattern, indexId + "." + n.ToString("00000000"));
    public static bool Index_IsNumberedFileKey(string[] key) => key.MatchesPattern(indexFilePattern) && hasNumberedFileName(key, 4);
    /// <summary>All state files of one index, oldest first: the legacy unnumbered file (if present), then the numbered files.</summary>
    public static string[][] Index_GetAllFileKeys(IIOProvider io, string indexId) {
        List<string[]> keys = [];
        var legacy = Index_GetLegacyFileKey(indexId);
        if (io.Exists(legacy)) keys.Add(legacy);
        keys.AddRange(io.Search(fill(indexFilePattern, indexId + ".*")).Where(k => hasNumberedFileName(k, 4)));
        return [.. keys];
    }
    public static string[]? Index_GetNewestFileKey(IIOProvider io, string indexId) => Index_GetAllFileKeys(io, indexId).Where(Index_IsNumberedFileKey).LastOrDefault();
    public static string[] Index_NextFileKey(string indexId, string[][] existingKeys) {
        var lastNumbered = existingKeys.LastOrDefault(Index_IsNumberedFileKey);
        return lastNumbered == null ? Index_GetFileKey(indexId, 1) : nextFileKey(lastNumbered, n => Index_GetFileKey(indexId, n));
    }
    /// <summary>Every index state file of every index, numbered and legacy.</summary>
    public static string[][] Index_GetAll(IIOProvider io) {
        return [.. io.Search(indexFilePattern)];
    }
    public static string[][] Index_GetAllNumbered(IIOProvider io) => [.. io.Search(indexFilePattern).Where(k => hasNumberedFileName(k, 4))];
    /// <summary>What the numbered index state files take, from one listing of the state folder.</summary>
    public static long Index_SizeOfAllNumbered(IIOProvider io) => io.SearchFiles(indexFilePattern).Where(f => hasNumberedFileName(f.KeyOf(), 4)).Sum(f => f.Size);


    public static string[] WAL_GetFileKey(int n) => fill(walFilePattern, n.ToString("00000000"));
    public static string[][] WAL_GetAllFileKeys(IIOProvider io) => [.. io.Search(walFilePattern)];
    public static string[] WAL_GetSecondaryFileKey() => walSecondaryFilePattern;
    public static string[] WAL_GetLatestFileKey(IIOProvider io) => WAL_GetAllFileKeys(io).LastOrDefault() ?? WAL_GetFileKey(1);
    public static string[] WAL_NextFileKey(IIOProvider io) => nextFileKey(WAL_GetLatestFileKey(io), WAL_GetFileKey);
    public static DateTime WAL_GetBackUpDateTimeFromFileKey(string[] fileKey) => backupDateTime(fileKey);
    public static string[][] WAL_GetAllBackUpFileKeys(IIOProvider io) => [.. io.Search(walFileBackupPattern)];
    /// <summary>The database log files and the backups of them as listed, each in key order, from one listing of their folder each.</summary>
    public static List<FileMeta> WAL_GetAllFilesAndBackUps(IIOProvider io) => [.. io.SearchFiles(walFilePattern), .. io.SearchFiles(walFileBackupPattern)];
    /// <summary>What every backup takes, from one listing of the backup folder.</summary>
    public static long WAL_SizeOfAllBackUpFiles(IIOProvider io) => io.SearchFiles(walFileBackupPattern).Sum(f => f.Size);
    /// <summary>Whether the key names a database log file in the data folder (data/db.00000001.bin).
    /// For listings that are already in hand: the search helpers above list a provider's files again.</summary>
    public static bool WAL_IsFileKey(string[] fileKey) => fileKey.MatchesPattern(walFilePattern);
    /// <summary>Whether the key names a database backup in the backup folder (backup/db.2026-01-31-02-00-00.bkup).</summary>
    public static bool WAL_IsBackUpFileKey(string[] fileKey) => fileKey.MatchesPattern(walFileBackupPattern);
    public static string[] WAL_GetFileKeyForBackup(DateTime dt, bool keepForever)
        => fill(keepForever ? walFileBackupPatternKeepForever : walFileBackupPattern, dateTimeStamp(dt));
    public static bool WAL_KeepForever(string[] fileKey) => fileKey.MatchesPattern(walFileBackupPatternKeepForever);

    public static string[] FileStore_GetFileKey(int n) => fill(fileStorePattern, n.ToString("00000000"));
    public static string[][] FileStore_GetAllFileKeys(IIOProvider io) => [.. io.Search(fileStorePattern)];
    public static string[] FileStore_GetLatestFileKey(IIOProvider io) => FileStore_GetAllFileKeys(io).LastOrDefault() ?? FileStore_GetFileKey(1);
    public static string[] FileStore_NextFileKey(IIOProvider io) => nextFileKey(FileStore_GetLatestFileKey(io), FileStore_GetFileKey);
    public static DateTime FileStore_GetBackUpDateTimeFromFileKey(string[] fileKey) => backupDateTime(fileKey);
    public static string[][] FileStore_GetAllBackUpFileKeys(IIOProvider io) => [.. io.Search(fileStoreBackupPattern)];
    public static string[] FileStore_GetFileKeyForBackup(DateTime dt, bool keepForever)
        => fill(keepForever ? fileStoreBackupPatternKeepForever : fileStoreBackupPattern, dateTimeStamp(dt));
    public static bool FileStore_KeepForever(string[] fileKey) => fileKey.MatchesPattern(fileStoreBackupPatternKeepForever);

    static string[] nextFileKey(string[] fileKey, Func<int, string[]> getFileKey) => getFileKey(int.Parse(fileKey.FileName().Split('.')[^2]) + 1);
    // written as backupDateTime reads it back, in the invariant culture: in one with another calendar (Thai Buddhist,
    // Um Al-Qura) the year came out as 2569 or 1447, and the automatic backup never found the hour's backup again
    static string dateTimeStamp(DateTime dt) => dt.ToString(dateTimeTemplate, System.Globalization.CultureInfo.InvariantCulture);
    static DateTime backupDateTime(string[] fileKey) => DateTime.SpecifyKind(DateTime.ParseExact(fileKey.FileName().Split('.')[^2], dateTimeTemplate, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

    public static string[] MapperDll_GetFileKey(ulong hash) => fill(mapperDllFilePattern, hash.ToString());
    public static string[][] MapperDll_GetAllFileKeys(IIOProvider io) => [.. io.Search(mapperDllFilePattern)];

    /// <summary>The folder holding every file of one log: logs/{key}, the key lowercased.</summary>
    public static string[] Logger_FolderKey(string loggerKey) => [LogFolderName, loggerKey.ToLowerInvariant()];
    /// <summary>The key of the log a file named log.{key}.... belongs to - a key has no dots, so it is the
    /// second part of the name - or null for any other name.</summary>
    public static string? Logger_KeyOfFileName(string fileName) {
        var parts = fileName.Split('.');
        return parts.Length >= 3 && parts[0] == loggerNamePrefix && parts[1].Length > 0 ? parts[1] : null;
    }
    /// <summary>The folder of the log a file named log.{key}.... belongs to (see <see cref="Logger_KeyOfFileName"/>),
    /// or the log folder itself for any other name.</summary>
    public static string[] Logger_FolderKeyOfFileName(string fileName)
        => Logger_KeyOfFileName(fileName) is { } key ? Logger_FolderKey(key) : [LogFolderName];
    public static string[] Logger_GetStatistics(string loggerKey) => [.. Logger_FolderKey(loggerKey), loggerNamePrefix + loggerFilePartDelim + loggerKey + loggerFilePartDelim + loggerStatisticsSuffix + loggerBinaryExt];
    public static string[] Logger_GetStatisticsBackUp(string loggerKey) {
        var key = Logger_GetStatistics(loggerKey);
        return [.. key[..^1], key.FileName() + loggerBkUpExt];
    }
    /// <summary>The file name of a log's definition, in whichever folder the definitions are kept: {key}.json.</summary>
    public static string Logger_DefinitionFileName(string loggerKey) => loggerKey + loggerDefinitionExt;
    /// <summary>Whether a file name is a definition's: {key}.json.</summary>
    public static bool Logger_IsDefinitionFileName(string fileName)
        => fileName.Length > loggerDefinitionExt.Length && fileName.EndsWith(loggerDefinitionExt, StringComparison.OrdinalIgnoreCase);
    /// <summary>Where a log's definition is kept when it is kept with the log's files: {key}.json in the log folder.</summary>
    public static string[] Logger_GetDefinition(string loggerKey) => [LogFolderName, Logger_DefinitionFileName(loggerKey)];
    /// <summary>The keys of every definition kept in the log folder.</summary>
    public static string[][] Logger_GetAllDefinitionFileKeys(IIOProvider io) => [.. io.Search(loggerDefinitionFilePattern).Where(k => Logger_IsDefinitionFileName(k.FileName()))];
    /// <summary>The file name prefix (inside the log's folder) of one log's files for the given interval.</summary>
    public static string Logger_NamePrefix(string logName, FileInterval fileInterval) => loggerNamePrefix + loggerFilePartDelim + logName + loggerFilePartDelim + fileInterval.ToString().ToLower() + loggerFilePartDelim;
    public static string[] Logger_FileNameBin(string logName, FileInterval fileInterval, DateTime floored) => logger_FileName(logName, fileInterval, floored, loggerBinaryExt);
    public static string[] Logger_FileNameTxt(string logName, FileInterval fileInterval, DateTime floored) => logger_FileName(logName, fileInterval, floored, loggerTextExt);
    public static List<DateTime> Logger_FileDatesBin(IIOProvider io, string logName, FileInterval fileInterval) => getLogFileDates(io, logName, fileInterval, loggerBinaryExt);
    public static List<DateTime> Logger_FileDatesTxt(IIOProvider io, string logName, FileInterval fileInterval) => getLogFileDates(io, logName, fileInterval, loggerTextExt);
    static string[] logger_FileName(string logName, FileInterval fileInterval, DateTime floored, string fileExt) => [.. Logger_FolderKey(logName), (Logger_NamePrefix(logName, fileInterval) + (fileInterval switch {
            FileInterval.Minute => floored.ToString("yyyy-MM-dd-HH-mm"),
            FileInterval.Hour => floored.ToString("yyyy-MM-dd-HH"),
            FileInterval.Day => floored.ToString("yyyy-MM-dd"),
            FileInterval.Month => floored.ToString("yyyy-MM"),
            _ => throw new NotImplementedException(),
        })).ToLower() + fileExt];
    static DateTime logger_ParseFileName(string fileName, string logName, FileInterval fileInterval, string fileExt) {
        var datePart = fileName[Logger_NamePrefix(logName, fileInterval).Length..];
        datePart = datePart.Substring(0, datePart.Length - fileExt.Length);
        return DateTime.SpecifyKind(DateTime.ParseExact(datePart, fileInterval switch {
            FileInterval.Minute => "yyyy-MM-dd-HH-mm",
            FileInterval.Hour => "yyyy-MM-dd-HH",
            FileInterval.Day => "yyyy-MM-dd",
            FileInterval.Month => "yyyy-MM",
            _ => throw new NotImplementedException(),
        }, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);
    }
    static string[] logFilePattern(string logName, FileInterval fileInterval, string fileExt) => [.. Logger_FolderKey(logName), Logger_NamePrefix(logName, fileInterval) + "*" + fileExt];
    static List<DateTime> getLogFileDates(IIOProvider io, string logName, FileInterval fileInterval, string fileExt) {
        return io.Search(logFilePattern(logName, fileInterval, fileExt)).Select(f => logger_ParseFileName(f.FileName(), logName, fileInterval, fileExt)).OrderBy(i => i).ToList();
    }
    /// <summary>A log's binary files in a listing of its folder (<see cref="Logger_FolderKey"/>), oldest first.</summary>
    public static List<(DateTime Date, FileMeta File)> Logger_FilesBin(IEnumerable<FileMeta> listing, string logName, FileInterval fileInterval) => logFiles(listing, logName, fileInterval, loggerBinaryExt);
    /// <summary>A log's text files in a listing of its folder (<see cref="Logger_FolderKey"/>), oldest first.</summary>
    public static List<(DateTime Date, FileMeta File)> Logger_FilesTxt(IEnumerable<FileMeta> listing, string logName, FileInterval fileInterval) => logFiles(listing, logName, fileInterval, loggerTextExt);
    static List<(DateTime Date, FileMeta File)> logFiles(IEnumerable<FileMeta> listing, string logName, FileInterval fileInterval, string fileExt) {
        var pattern = logFilePattern(logName, fileInterval, fileExt);
        return [.. listing.Select(f => (Key: f.KeyOf(), File: f)).Where(f => f.Key.MatchesPattern(pattern))
            .Select(f => (logger_ParseFileName(f.Key.FileName(), logName, fileInterval, fileExt), f.File)).OrderBy(f => f.Item1)];
    }

    public static string[] Queue_GetFileKey(string ext) => [StateFolderName, queueFileName + "." + ext];

    /// <summary>The note holding the last revert window's start; see RevertMark.</summary>
    public static string[] RevertMarkFileKey => revertMarkFileKey;

    /// <summary>The scheduler's memory of its schedules and runs; see Jobs.</summary>
    public static string[] Scheduler_GetStateFileKey() => schedulerStateFileKey;

    /// <summary>The draft model of the datamodel editor; there is one per database.</summary>
    public static string[] Datamodel_DraftFileKey => datamodelDraftFileKey;
    /// <summary>The datamodel overrides made on this installation, on the database's storage.</summary>
    public static string[] Datamodel_OverridesFileKey => datamodelOverridesFileKey;
    /// <summary>The history file for a model that was active at the given (UTC) time.</summary>
    public static string[] Datamodel_GetHistoryFileKey(DateTime utc) => fill(datamodelHistoryFilePattern, dateTimeStamp(utc));
    /// <summary>Whether the key names a datamodel history file (the draft has the same shape but no timestamp).</summary>
    public static bool Datamodel_IsHistoryFileKey(string[] key) => key.MatchesPattern(datamodelHistoryFilePattern) && !key.IsSameKey(datamodelDraftFileKey)
        && DateTime.TryParseExact(key.FileName().Split('.')[^2], dateTimeTemplate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
    /// <summary>All datamodel history files, oldest first.</summary>
    public static string[][] Datamodel_GetAllHistoryFileKeys(IIOProvider io) => [.. io.Search(datamodelHistoryFilePattern).Where(Datamodel_IsHistoryFileKey)];
    /// <summary>The history files as listed, oldest first, with their sizes.</summary>
    public static List<FileMeta> Datamodel_GetAllHistoryFiles(IIOProvider io) => [.. io.SearchFiles(datamodelHistoryFilePattern).Where(f => Datamodel_IsHistoryFileKey(f.KeyOf()))];
    public static DateTime Datamodel_GetHistoryDateTimeFromFileKey(string[] fileKey) => backupDateTime(fileKey);

    // Before the folder layout every file lived in the storage root. The startup migration moves
    // those files into their folders using the helpers below.
    /// <summary>The keys of the files directly in the storage root, listed once for all the legacy helpers below:
    /// on blob storage a search of the root per pattern listed every blob in the container.</summary>
    public static string[][] RootFileKeys(IIOProvider io) => [.. io.GetFiles([], recursive: false).Select(f => f.KeyOf())];
    static string[][] matching(string[][] keys, params string[][] patterns)
        => [.. patterns.SelectMany(p => keys.Where(k => k.MatchesPattern(p)).OrderBy(k => k.AsKeyString()))];
    public static string[][] WAL_GetLegacyRootFileKeys(IIOProvider io) => WAL_GetLegacyRootFileKeys(RootFileKeys(io));
    public static string[][] WAL_GetLegacyRootFileKeys(string[][] rootKeys) => matching(rootKeys, ["db.*.bin"]);
    /// <summary>Where the secondary log was kept before it was data/secondary.bin: data/db.log, and db.log
    /// in the storage root before the folder layout. Moved to <see cref="WAL_GetSecondaryFileKey"/> at open.</summary>
    public static string[][] WAL_GetOldSecondaryFileKeys() => [[DataFolderName, "db.log"], ["db.log"]];
    public static string[] MapLegacyRootFileKeyToDataFolder(string[] legacyRootFileKey) => [DataFolderName, .. legacyRootFileKey];
    /// <summary>Database and file store backups in the storage root; they now live in the bkup folder.</summary>
    public static string[][] Legacy_GetRootBackupFileKeys(IIOProvider io) => Legacy_GetRootBackupFileKeys(RootFileKeys(io));
    public static string[][] Legacy_GetRootBackupFileKeys(string[][] rootKeys) => matching(rootKeys, ["db.*.bkup"], ["files.*.bkup"]);
    /// <summary>State snapshot, index states and their record, mapper dlls and queue files in the storage root; they now live in the state folder.</summary>
    public static string[][] Legacy_GetRootStateFileKeys(IIOProvider io) => Legacy_GetRootStateFileKeys(RootFileKeys(io));
    public static string[][] Legacy_GetRootStateFileKeys(string[][] rootKeys)
        => matching(rootKeys, ["state.bin"], ["state.*.bin"], ["index.*.bin"], [State_IndexRecordFileKey[^1]], ["mapper.*.dll"], ["queue.*"]);
    /// <summary>Logger files and the critical error log in the storage root; they now live in the log folder.</summary>
    public static string[][] Legacy_GetRootLoggerFileKeys(IIOProvider io) => Legacy_GetRootLoggerFileKeys(RootFileKeys(io));
    public static string[][] Legacy_GetRootLoggerFileKeys(string[][] rootKeys) => matching(rootKeys, ["log.*"], ["critical.error.txt"]);
    /// <summary>
    /// The files of one log kept directly in the log folder of the builds from 23 August to 6 October 2026,
    /// <see cref="LegacyLogFolderName"/>: log/log.{key}...., the key compared without regard to case. A disk
    /// provider lists only the folders in use today, which that one no longer is, so a provider with a local
    /// folder is read from the disk itself; that is also a single look at one folder where nothing is left
    /// to move, as a log store asks again for every log it opens.
    /// </summary>
    public static string[][] Legacy_GetLogFolderLoggerFileKeys(IIOProvider io, string loggerKey) {
        string[] folder = [LegacyLogFolderName];
        string[][] keys;
        if (io.TryGetLocalFolderPath(folder, out var local)) {
            keys = Directory.Exists(local) ? [.. Directory.EnumerateFiles(local).Select(path => (string[])[.. folder, Path.GetFileName(path)])] : [];
        } else {
            keys = [.. io.GetFiles(folder, recursive: false).Select(f => f.KeyOf())];
        }
        return [.. matching(keys, [LegacyLogFolderName, loggerNamePrefix + loggerFilePartDelim + "*"])
            .Where(k => string.Equals(Logger_KeyOfFileName(k.FileName()), loggerKey, StringComparison.OrdinalIgnoreCase))];
    }
    /// <summary>
    /// The file name the ai cache had in the root of its local disk folder before it moved into the
    /// prefixed indexes folder (where the prefix left the file name), or null when the cache type
    /// has no file. The cache lives on the local disk outside the IO providers, so this is a plain
    /// file name for the server layer's migration.
    /// </summary>
    public static string? GetLegacyRootAiCacheFileName(AIProviderCacheType? cacheProvider) {
        return cacheProvider switch {
            AIProviderCacheType.Native => "native.ai.cache.bin",
            _ => null,
        };
    }
    /// <summary>
    /// The key the ai cache had in the indexes folder before it was named for what it holds
    /// (native.ai.cache.bin, now native.embedding.cache.bin), or null when its name has not changed.
    /// </summary>
    public static string[]? GetLegacyAiCacheFileKey(AIProviderCacheType? cacheProvider, string? owner = null) {
        return cacheProvider switch {
            AIProviderCacheType.Native => [indexStoreFolderPattern, "native.ai." + (owner == null ? "" : owner + ".") + "cache.bin"],
            _ => null,
        };
    }

    #region Index engine storage (static: no prefix, they sit below IndexStoreFolderKey)

    /// <summary>Folder of the native KV value index engine.</summary>
    public static string IndexEngine_NativeKvFolderKey => indexEngineNativeKvFolder;
    /// <summary>The native KV engine's database file, inside <see cref="IndexEngine_NativeKvFolderKey"/>.</summary>
    public static string IndexEngine_NativeKvFileKey => indexEngineNativeKvFile;
    /// <summary>The native KV engine's facet-set sidecar, inside <see cref="IndexEngine_NativeKvFolderKey"/>.</summary>
    public static string IndexEngine_FacetSetsFileKey => indexEngineFacetSetsFile;
    /// <summary>Marker next to an engine file asking the next open to discard it and rebuild from the log.</summary>
    public static string IndexEngine_RebuildFlagFileKey(string engineFileKey) => engineFileKey + indexEngineRebuildFlagSuffix;
    /// <summary>Where an engine file found corrupt at open is kept for inspection (the latest one only).</summary>
    public static string IndexEngine_CorruptCopyFileKey(string engineFileKey) => engineFileKey + indexEngineCorruptCopySuffix;
    /// <summary>
    /// The name of an engine file's generation: the file itself for the first, "nativekv.2.db" for the second.
    /// An engine starts a new generation when its file is held by a process that no longer runs a database.
    /// </summary>
    public static string IndexEngine_GenerationFileKey(string engineFileKey, int generation) {
        if (generation <= 1) return engineFileKey;
        var extension = Path.GetExtension(engineFileKey);
        return engineFileKey[..^extension.Length] + "." + generation + extension;
    }
    /// <summary>Which generation of <paramref name="engineFileKey"/> a file name is, or 0 when it is none.</summary>
    public static int IndexEngine_GenerationOf(string fileName, string engineFileKey) {
        if (string.Equals(fileName, engineFileKey, StringComparison.OrdinalIgnoreCase)) return 1;
        var extension = Path.GetExtension(engineFileKey);
        var stem = engineFileKey[..^extension.Length] + ".";
        if (!fileName.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return 0;
        var middle = fileName[stem.Length..^extension.Length];
        return middle.Length > 0 && middle.All(char.IsAsciiDigit) && int.TryParse(middle, out var n) && n > 1 ? n : 0;
    }
    /// <summary>Folder of the built-in disk text index engine; each word index gets a subfolder below it.</summary>
    public static string IndexEngine_TextIndexFolderKey => indexEngineTextIndexFolder;
    /// <summary>The disk text index engine's WAL-file-id marker, inside <see cref="IndexEngine_TextIndexFolderKey"/>.</summary>
    public static string IndexEngine_TextIndexWalIdFileKey => indexEngineTextIndexWalIdFile;
    /// <summary>
    /// Folder of one disk text word index, below <see cref="IndexEngine_TextIndexFolderKey"/>. A word
    /// index id is already unique per property, culture and sub key, so the id itself names the
    /// folder; it is lowercased so the name is identical on case sensitive and case insensitive
    /// file systems. Invariant lowercasing, because the current culture must not decide the folder
    /// name: under a Turkish locale a culture code such as "it-IT" would lowercase to "ıt-ıt", and
    /// the index would look fresh (and be rebuilt) on the next open.
    /// </summary>
    public static string IndexEngine_TextIndexIndexFolderKey(string indexId) => indexId.ToLowerInvariant();
    /// <summary>Folder of the built-in disk vector index engine; each semantic index gets a subfolder below it.</summary>
    public static string IndexEngine_VectorIndexFolderKey => indexEngineVectorIndexFolder;
    /// <summary>Folder of one disk vector index, below <see cref="IndexEngine_VectorIndexFolderKey"/>.
    /// Same naming rule as <see cref="IndexEngine_TextIndexIndexFolderKey"/> and for the same reasons.</summary>
    public static string IndexEngine_VectorIndexIndexFolderKey(string indexId) => indexId.ToLowerInvariant();

    /// <summary>
    /// The sibling key to write to before atomically replacing <paramref name="fileKey"/>, so a
    /// crash mid-write cannot leave a half-written file in place of the real one. A binary extension
    /// is replaced rather than appended to, keeping the temp file out of ".bin" search patterns.
    /// </summary>
    public static string[] TempFileKey(string[] fileKey) => [.. fileKey[..^1], TempFileName(fileKey.FileName())];
    /// <summary>Same rule as <see cref="TempFileKey"/> for a single file name or a full local path
    /// (the index engines write real files on the local disk).</summary>
    public static string TempFileName(string fileNameOrPath)
        => fileNameOrPath.EndsWith(binaryExtension) ? fileNameOrPath[..^binaryExtension.Length] + tempExtension : fileNameOrPath + tempExtension;

    #endregion

    #region STATIC helpers:

    /// <summary>The description of a file, from the joined form of its key as listings carry it
    /// (<see cref="FileMeta.Key"/>); folder browsers may pass a bare file name.</summary>
    public static string FileTypeDescription(string fileKey) {
        var key = fileKey.SplitKey();
        if (key.Length == 0) return "-";
        if (key.MatchesPattern(walFilePattern)) return "Primary database file";
        if (key.MatchesPattern(walSecondaryFilePattern)) return "Secondary databasefile";
        if (key.MatchesPattern(walFileBackupPatternKeepForever)) return "Backup [Never expiring]";
        if (key.MatchesPattern(walFileBackupPattern)) return "Backup";
        if (key.MatchesPattern(aiCacheNativeFilePattern)) return "AI Cache";
        if (key.MatchesPattern([indexStoreFolderPattern, "native.embedding.*.cache.bin"])) return "AI Cache";
        if (key.MatchesPattern([indexStoreFolderPattern, "native.ai.cache.bin"]) || key.MatchesPattern([indexStoreFolderPattern, "native.ai.*.cache.bin"])) return "AI Cache";
        if (key.MatchesPattern([indexStoreFolderPattern, "native.*.cache.bin"])) return "Service answer cache";
        if (key.MatchesPattern(criticalErrorLogFilePattern)) return "Critical error log";
        if (key.MatchesPattern(autoRecoveryProcessRestartsFilePattern)) return "Auto-recovery process restarts";
        if (key.MatchesPattern(processJournalFilePattern)) return "Process journal";
        if (key.MatchesPattern(handoverRequestFilePattern)) return "Handover request";
        if (key.MatchesPattern(mapperDllFilePattern)) return "Mapper DLL";
        if (key.MatchesPattern(fileStorePattern)) return "Filestore";
        if (key.MatchesPattern(stateFilePattern) || key.MatchesPattern(stateFileLegacyPattern)) return "State";
        if (key.MatchesPattern([indexStoreFolderPattern])) return "Index Store";
        if (key.MatchesPattern(queueFileKeyPattern)) return "Task queue";
        if (key.IsSameKey(datamodelOverridesFileKey)) return "Datamodel overrides";
        if (key.MatchesPattern(loggerDefinitionFilePattern) && Logger_IsDefinitionFileName(key.FileName())) return "Log definition";
        if (key.MatchesPattern(loggerAllFilePattern)) return "Log file";
        if (key.MatchesPattern(indexFilePattern)) return "Index";
        // index engine files: unprefixed, inside their engine folder (see the region above); matched
        // on the last segment so both bare names and folder qualified keys get a description
        var name = key.FileName();
        if (IndexEngine_GenerationOf(name, indexEngineNativeKvFile) > 0) return "Native index engine";
        if (name == indexEngineFacetSetsFile) return "Facet cache";
        if (name.EndsWith(indexEngineRebuildFlagSuffix)) return "Index engine rebuild requested";
        if (name.EndsWith(indexEngineCorruptCopySuffix)) return "Corrupt index engine file, set aside";
        if (name == "native.embedding.cache.bin" || name == "native.ai.cache.bin") return "AI Cache";
        return "-";
    }

    /// <summary>The description of a folder, from its relative path in the joined form.</summary>
    /// <summary>What the folder at this relative path holds, in a few words, for listings. The
    /// primary data folders are named as such here as well; <see cref="IsPrimaryDataFolder"/> is
    /// what a caller should test to treat them differently.</summary>
    internal static string FolderTypeDescription(string relpath) {
        var key = relpath.SplitKey();
        if (key.Length == 0) return "-";
        // a primary data folder only carries the description at its own level: below it the names
        // are the store's own (hash folders in the file store), not something to describe
        if (key.Length > 1 && IsPrimaryDataFolder(relpath)) return "-";
        // log/{key}: the files of one log
        if (key.Length == 2 && string.Equals(key[0], LogFolderName, StringComparison.OrdinalIgnoreCase)) return "Files of one log";
        return key.FileName() switch {
            DataFolderName => "Database log files",
            StateFolderName => "State cache",
            BackupFolderName => "Backups",
            ConvertedFolderName => "Converted file cache",
            UploadFolderName => "Uploads still arriving",
            multiFileStoreFolderPattern => "File store",
            LogFolderName => "Logs",
            LegacyLogFolderName => "Logs (older layout, moved into logs/ as each log opens)",
            OverridesFolderName => "Changes made in the admin UI",
            InstallationFolderName => "This installation's id",
            ModelSourcesFolderName => "Data model files",
            var s when s.MatchesWildcard(indexStoreFolderPattern) => "Indexes",
            indexEngineNativeKvFolder => "Native index engine",
            var s when s.EndsWith(serviceFileCacheFolderSuffix) => "Service file cache",
            _ => "-",
        };
    }

    // leaving ample room for folder paths and extensions; a numbered index state file name (guid,
    // culture, sub key and an 8 digit number) can reach ~70 characters
    public const int MaxFileNameLength = 100;
    static HashSet<char> _legalFileKeyCharacters = "abcdefghijklmnopqrstuvwxyz0123456789()-–_. ".ToHashSet();
    public static bool IsFileKeyValid(string fileKey) {
        if (string.IsNullOrEmpty(fileKey)) return false;
        if (fileKey.Length > MaxFileNameLength)
            return false;
        foreach (var c in fileKey.ToLower())
            if (!_legalFileKeyCharacters.Contains(c))
                return false;
        return true;
    }
    public static void ValidateFileKeyPath(string[] path) {
        foreach (var c in path) {
            ValidateFileKeyString(c);
        }
    }
    public static string FilterLegalCharInFileKey(string? fileKey) {
        if (string.IsNullOrWhiteSpace(fileKey)) return "unnamed";
        var sb = new System.Text.StringBuilder();
        foreach (var c in fileKey.ToLower()) {
            if (_legalFileKeyCharacters.Contains(c)) sb.Append(c);
        }
        fileKey = sb.ToString().Trim();
        if (string.IsNullOrWhiteSpace(fileKey)) return "unnamed";
        return fileKey;
    }

    public static void ValidateFileKeyString(string fileKey) {
        // a segment must be a valid file name on its own, so a key can never escape the storage root
        if (string.IsNullOrEmpty(fileKey)) throwInvalidFileKey();
        if (fileKey == "." || fileKey == ".." || !IsFileKeyValid(fileKey)) throwInvalidFileKey();
    }
    static void throwInvalidFileKey() {
        throw new ArgumentException("Invalid file key. Name can only contain lowercase English letters, numbers, dash, space and underscores and have max length of " + MaxFileNameLength + " characters per path segment.");
    }
    // Plain folders (a disk provider pointed at an ordinary folder rather than at database storage,
    // see IOProviderDisk.PlainFolder) accept any name the file system does. The only thing a
    // segment must still not do is leave its folder: no separators, no "." or "..".
    static readonly HashSet<char> _invalidPlainNameCharacters = [.. Path.GetInvalidFileNameChars(), '/', '\\'];
    public const int MaxPlainFileNameLength = 255;
    /// <summary>Whether the segment is a legal file or folder name in a plain folder: not empty,
    /// not "." or "..", no path separators and none of the characters the OS forbids.</summary>
    public static bool IsPlainFileNameValid(string name) {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxPlainFileNameLength) return false;
        if (name == "." || name == ".." || name.EndsWith('.') && name.Trim('.').Length == 0) return false;
        foreach (var c in name) if (_invalidPlainNameCharacters.Contains(c)) return false;
        return true;
    }
    public static void ValidatePlainPath(string[] path) {
        foreach (var segment in path) {
            if (!IsPlainFileNameValid(segment)) throw new ArgumentException("Invalid file name \"" + segment + "\": it must be a legal file system name without path separators, and not \".\" or \"..\". ");
        }
    }
    static HashSet<char> _legalFilePrefixCharacters = "abcdefghijklmnopqrstuvwxyz0123456789".ToHashSet();
    public static bool IsFilePrefixValid(string prefix, [MaybeNullWhen(true)] out string? reason) {
        reason = null;
        if (string.IsNullOrEmpty(prefix)) return true;
        foreach (var word in storeNames) {
            if (prefix.Contains(word, StringComparison.OrdinalIgnoreCase)) {
                reason = $"Prefix cannot contain reserved word '{word}'.";
                return false;
            }
        }
        if (prefix.Length > 60) {
            reason = "Prefix is too long.";
            return false;
        }
        foreach (var c in prefix.ToLower()) {
            if (!_legalFilePrefixCharacters.Contains(c)) {
                reason = "Prefix can only contain lowercase letters and numbers. The following character is not allowed: " + c;
                return false;
            }
        }
        return true;
    }
    static void ValidateFilePrefixString(string prefix) {
        if (!IsFilePrefixValid(prefix, out var reason)) throw new ArgumentException("Invalid file prefix. " + reason);
    }

    #endregion

}
