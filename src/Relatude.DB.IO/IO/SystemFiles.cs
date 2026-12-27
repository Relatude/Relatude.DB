namespace Relatude.DB.IO;

/// <summary>A kind of file the database keeps: what it is called in a listing, and what it is for.</summary>
public sealed record SystemFileType(string Name, string Purpose);

/// <summary>
/// The kinds of files Relatude.DB keeps in a storage and in an installation's folders, told by a file's key, and those a
/// library built on it adds for its own (<see cref="Add"/>). A name is given one purpose only, as the admin UI finds the
/// purpose by the name.
/// </summary>
public static class SystemFiles {
    static readonly List<SystemFileType> _all = [];
    static SystemFileType type(string name, string purpose) {
        var made = new SystemFileType(name, purpose);
        _all.Add(made);
        return made;
    }

    // root
    static readonly SystemFileType _rewriteMarker = type("Rewrite marker", "Names the file a rewrite is writing, so the next open can delete it if the rewrite was cut short.");
    static readonly SystemFileType _fileStore = type("File store", "Uploaded files packed together in one large file.");
    // data
    static readonly SystemFileType _log = type("Primary database file", "The database itself: a log of everything saved. The highest number is the one in use.");
    static readonly SystemFileType _secondaryLog = type("Secondary database file", "A second log of everything saved since it was turned on. It is never truncated.");
    static readonly SystemFileType _secondaryConverting = type("Secondary database file, being converted", "A copy of the secondary log, made while its encryption is changed. It takes its place when done.");
    static readonly SystemFileType _handover = type("Handover request", "Written by a new server process to ask the one that has the database open to close it.");
    // files
    static readonly SystemFileType _uploaded = type("Uploaded file", "A file from a file property, stored under its hash or id.");
    static readonly SystemFileType _uploadedEncrypted = type("Uploaded file, encrypted", "A file from a file property, encrypted with the database's key.");
    // backup
    static readonly SystemFileType _backup = type("Backup", "A copy of the database file from the UTC time in its name. Restore it on the Storage page.");
    static readonly SystemFileType _backupForever = type("Backup [Never expiring]", "A copy of the database file that is kept when old backups are deleted.");
    static readonly SystemFileType _fileStoreBackup = type("File store backup", "A copy of a file store that packs its files in one large file.");
    // state
    static readonly SystemFileType _state = type("State", "A snapshot, so the database opens without reading its whole log. Rebuilt if missing.");
    static readonly SystemFileType _index = type("Index", "A saved copy of an index that is kept in memory. Rebuilt if missing.");
    static readonly SystemFileType _indexRecord = type("Index record", "What the indexes were made with: languages, stop words and AI model.");
    static readonly SystemFileType _mapper = type("Mapper DLL", "Code compiled from the data model. Compiled again when the model changes.");
    static readonly SystemFileType _queue = type("Task queue", "Background tasks waiting to run, kept so they survive a restart.");
    static readonly SystemFileType _revertMark = type("Revert mark", "Where the last revert window began.");
    static readonly SystemFileType _schedules = type("Schedule history", "When each schedule last ran, and how its latest runs went.");
    static readonly SystemFileType _temporary = type("Temporary file", "A file being written. It replaces the real one when it is complete.");
    // indexes
    static readonly SystemFileType _aiCache = type("AI Cache", "Embeddings already made by the AI, so the same text is not paid for twice.");
    static readonly SystemFileType _serviceCache = type("Service answer cache", "Answers from AI, translation and other services, so the same request is not paid for twice.");
    static readonly SystemFileType _serviceFileCache = type("Service file cache", "Sound made by the voice service, so the same text is not paid for twice.");
    static readonly SystemFileType _stateStore = type("State store", "The database's state, when it is kept on disk and not in memory. Rebuilt if missing.");
    static readonly SystemFileType _kv = type("Native index engine", "The indexes of property values, kept on disk. Rebuilt if missing.");
    static readonly SystemFileType _facets = type("Facet cache", "Facet values saved when the database closed, so the first filters after a start are fast.");
    static readonly SystemFileType _rebuildFlag = type("Index engine rebuild requested", "Tells the next open to discard the index file beside it and build it again.");
    static readonly SystemFileType _corrupt = type("Corrupt index engine file, set aside", "An index file that could not be read. Kept for inspection and not used by the database.");
    static readonly SystemFileType _textMarker = type("Text index marker", "Which database file the text indexes were made from.");
    static readonly SystemFileType _textManifest = type("Text index manifest", "The list of parts a text index is made of.");
    static readonly SystemFileType _textPart = type("Text index part", "Words and where they are found, for text search. Rebuilt if missing.");
    static readonly SystemFileType _vectorManifest = type("Vector index manifest", "The list of parts a vector index is made of.");
    static readonly SystemFileType _vectorPart = type("Vector index part", "Embeddings of the content, for search by meaning.");
    static readonly SystemFileType _historyState = type("Change history index", "How far the change history has been read, and which files hold it.");
    static readonly SystemFileType _historyChanges = type("Change history, changes", "Every change found in one database file, for the change history. Rebuilt if missing.");
    static readonly SystemFileType _historyLinks = type("Change history, relations", "Every relation added or removed in one database file, for the change history.");
    // logs
    static readonly SystemFileType _criticalErrors = type("Critical error log", "Serious errors, such as a database that could not open.");
    static readonly SystemFileType _processRestarts = type("Auto-recovery process restarts", "When auto-recovery restarted the process, so it does not do it too often.");
    static readonly SystemFileType _journal = type("Process journal", "When each server process opened the database, was told to stop and closed it.");
    static readonly SystemFileType _logDefinition = type("Log definition", "The columns, statistics and settings of a log.");
    static readonly SystemFileType _logFile = type("Log file", "The entries of a log for the period in the file's name.");
    static readonly SystemFileType _logText = type("Log file as text", "The same entries as the log file, as plain text.");
    static readonly SystemFileType _logStatistics = type("Log statistics", "Counts and sums of a log's entries, for its graphs.");
    static readonly SystemFileType _logStatisticsBackup = type("Log statistics backup", "The previous copy of a log's statistics.");
    // datamodels, modelsources, graphql, overrides, installation
    static readonly SystemFileType _modelDraft = type("Datamodel draft", "Changes made in the datamodel editor that are not active yet.");
    static readonly SystemFileType _modelHistory = type("Datamodel history", "The data model as it was at the UTC time in the file's name.");
    static readonly SystemFileType _modelFile = type("Model file", "Node types made in the datamodel editor and not in code.");
    static readonly SystemFileType _graphQL = type("GraphQL endpoint", "The definition of a GraphQL endpoint.");
    static readonly SystemFileType _settingsOverrides = type("Settings overrides", "Settings changed in the admin UI on this installation.");
    static readonly SystemFileType _modelOverrides = type("Datamodel overrides", "Changes made to the data model in the admin UI on this installation.");
    static readonly SystemFileType _customOverrides = type("Custom settings overrides", "The application's own settings, changed in the admin UI on this installation.");
    static readonly SystemFileType _installation = type("Installation id", "Part of the id Relatude Services knows this installation by.");
    // converted, uploads
    static readonly SystemFileType _converted = type("Converted file", "A resized picture, or a video, sound or text made from an upload. Made again when needed.");
    static readonly SystemFileType _convertedMeta = type("File details", "The width, height and length read from an uploaded file.");
    static readonly SystemFileType _convertedStatus = type("Failed conversion", "Why a file could not be converted.");
    static readonly SystemFileType _convertedGeneration = type("Conversion cache id", "Changes when the converted files are deleted, so browsers fetch them again.");
    static readonly SystemFileType _converting = type("Conversion in progress", "A converted file being written.");
    static readonly SystemFileType _uploading = type("Upload in progress", "A file that is still being uploaded.");
    static readonly SystemFileType _benchmark = type("Benchmark file", "Written by a storage benchmark, which deletes it when it ends.");
    // what Relatude.DB.Web keeps in a database's storage, and any of Relatude.CMS's files it has not described itself
    static readonly SystemFileType _sitemap = type("Sitemap", "Addresses of a site's pages, for search engines.");
    static readonly SystemFileType _sitemapManifest = type("Sitemap manifest", "The list of a site's sitemap files, and when each was made.");
    static readonly SystemFileType _indexNow = type("IndexNow key", "Proves to search engines that notices of changed pages come from this site.");
    static readonly SystemFileType _cms = type("Relatude.CMS file", "Kept by Relatude.CMS for itself.");
    // Relatude.Settings
    static readonly SystemFileType _settings = type("Settings", "The installation's databases, storages and settings, deployed with the application.");
    static readonly SystemFileType _sharedModel = type("Shared datamodel overrides", "Changes to the data model that are deployed with the application.");
    static readonly SystemFileType _customSettings = type("Custom settings", "The application's own settings, deployed with the application.");

    sealed record Added(string[] Pattern, SystemFileType Type);
    static readonly Lock _adding = new();
    static volatile Added[] _added = [];

    /// <summary>
    /// Adds a kind of file a library keeps, as Relatude.CMS does with its own. The pattern is a key with at most one * in
    /// each segment, for any text ("cms/modules/*.json"). Patterns may share a name when they share its purpose, and a
    /// pattern added again takes the place of the one before.
    /// </summary>
    public static void Add(string pattern, string name, string purpose) {
        var parts = pattern.ToLowerInvariant().SplitKey();
        lock (_adding) {
            var others = _added.Where(a => !a.Pattern.SequenceEqual(parts)).ToArray();
            if (_all.Concat(others.Select(a => a.Type)).Any(t => t.Name == name && t.Purpose != purpose)) throw new ArgumentException("There is a type of file named \"" + name + "\" with another purpose. ");
            _added = [.. others, new(parts, new(name, purpose))];
        }
    }

    /// <summary>
    /// Adds the two files of a set of custom settings (ICustomSettingsDefinition), by its file key: the one deployed with
    /// the application and the one with what is set on the installation. <paramref name="holds"/> says what the settings
    /// are, as the start of a sentence.
    /// </summary>
    public static void AddSettings(string fileKey, string name, string holds) {
        foreach (var folder in new[] { "", "*/" }) Add(InstallationFolders.Settings + "/" + folder + fileKey + ".json", name, holds + ", as deployed with the application.");
        Add(FileKeyUtility.OverridesFolderName + "/" + fileKey + ".overrides.json", name + " overrides", holds + ", as set on this installation.");
    }

    /// <summary>Every kind there is.</summary>
    public static IReadOnlyList<SystemFileType> All => [.. _all, .. _added.Select(a => a.Type).Distinct()];

    /// <summary>
    /// What the file with this key is, or null for one the database knows nothing of. The key is relative to a storage's
    /// root, or to the application's root for a file in Relatude.Settings or Relatude.Data.
    /// </summary>
    public static SystemFileType? Of(string[] key) {
        if (key.Length == 0) return null;
        var parts = Array.ConvertAll(key, part => part.ToLowerInvariant());
        if (parts.Length > 1 && same(parts[0], InstallationFolders.Data)) parts = parts[1..];
        foreach (var added in _added) if (matches(parts, added.Pattern)) return added.Type;
        if (parts.Length > 1 && same(parts[0], InstallationFolders.Settings)) return ofSettings(parts[1..]);
        var name = parts[^1];
        return parts.Length == 1 ? ofRoot(name) : ofFolder(parts, name) ?? ofEngine(name);
    }

    static SystemFileType? ofRoot(string name) => name switch {
        "rewrite.flag" => _rewriteMarker,
        _ when between(name, "files.", ".bin") => _fileStore,
        _ => ofEngine(name), // a listing may give a file's name alone
    };

    static SystemFileType? ofFolder(string[] parts, string name) {
        switch (parts[0]) {
            case FileKeyUtility.DataFolderName:
                if (name is "secondary.bin" or "db.log") return _secondaryLog;
                if (name == "secondary.converting.bin") return _secondaryConverting;
                if (name == "handover.request.txt") return _handover;
                return between(name, "db.", ".bin") ? _log : null;
            case FileKeyUtility.BackupFolderName:
                if (between(name, "db.bkup.keep.", ".bkup")) return _backupForever;
                if (between(name, "db.", ".bkup")) return _backup;
                return between(name, "files.", ".bkup") ? _fileStoreBackup : null;
            case FileKeyUtility.StateFolderName:
                return ofState(name);
            case FileKeyUtility.LogFolderName or FileKeyUtility.LegacyLogFolderName:
                return ofLogs(parts, name);
            case FileKeyUtility.DatamodelsFolderName:
                if (name == "datamodel.draft.json") return _modelDraft;
                return between(name, "datamodel.", ".json") ? _modelHistory : null;
            case FileKeyUtility.GraphQLFolderName:
                return json(name) ? _graphQL : null;
            case FileKeyUtility.OverridesFolderName:
                if (name == "relatude.db.overrides.json") return _settingsOverrides;
                if (name == "datamodel.overrides.json") return _modelOverrides;
                return definition(parts, name) ?? (ends(name, ".overrides.json") ? _customOverrides : null);
            case FileKeyUtility.InstallationFolderName:
                return name == "installation.json" ? _installation : null;
            case FileKeyUtility.ModelSourcesFolderName:
                return json(name) ? _modelFile : null;
            case FileKeyUtility.ConvertedFolderName:
                if (name == "generation") return _convertedGeneration;
                if (ends(name, ".part")) return _converting;
                if (ends(name, ".status")) return _convertedStatus;
                return ends(name, ".filemeta") ? _convertedMeta : _converted;
            case FileKeyUtility.UploadFolderName:
                return starts(name, "io-benchmark-") ? _benchmark : _uploading;
            case "web":
                if (name == "indexnow-key.txt") return _indexNow;
                if (parts[1] != "sitemap") return null;
                return name == "manifest.json" ? _sitemapManifest : ends(name, ".xml") ? _sitemap : null;
            case "cms":
                return _cms;
        }
        if (parts[0] == FileKeyUtility.MultiFileStoreFolderKey) return ends(name, ".rdbx") ? _uploadedEncrypted : _uploaded;
        if (parts[0] == FileKeyUtility.IndexStoreFolderKey) return ofIndexes(parts, name);
        return null;
    }

    static SystemFileType? ofState(string name) => name switch {
        "state.bin" => _state,
        "indexrecord.json" => _indexRecord,
        "revert.txt" => _revertMark,
        "schedules.json" => _schedules,
        _ when between(name, "state.", ".bin") => _state,
        _ when between(name, "index.", ".bin") => _index,
        _ when between(name, "mapper.", ".dll") => _mapper,
        _ when starts(name, "queue.") => _queue,
        _ when ends(name, ".tmp") => _temporary,
        _ => null,
    };

    static SystemFileType? ofLogs(string[] parts, string name) {
        if (parts.Length == 2) {
            if (name == "critical.error.txt") return _criticalErrors;
            if (name == "auto-recovery.process-restarts.txt") return _processRestarts;
            if (name == "process.journal.txt") return _journal;
            if (json(name)) return _logDefinition;
        }
        if (!starts(name, "log.")) return null;
        if (ends(name, ".statistics.bin")) return _logStatistics;
        if (ends(name, ".statistics.bin.bkup")) return _logStatisticsBackup;
        return ends(name, ".txt") ? _logText : _logFile;
    }

    static SystemFileType? ofIndexes(string[] parts, string name) {
        if (between(name, "native.", ".cache.bin")) return starts(name, "native.embedding.") || starts(name, "native.ai.") ? _aiCache : _serviceCache;
        var folder = parts[1];
        if (parts.Length > 2 && ends(folder, ".cache")) return _serviceFileCache;
        if (parts.Length > 2 && folder == "history") {
            if (ends(name, ".tmp")) return _temporary;
            return name == "history.json" ? _historyState : starts(name, "changes.") ? _historyChanges : starts(name, "links.") ? _historyLinks : null;
        }
        // {engine id}/textindex/{index id}/..., and without the engine's folder in installations from before it
        if (parts.Contains(FileKeyUtility.IndexEngine_TextIndexFolderKey)) {
            if (name == FileKeyUtility.IndexEngine_TextIndexWalIdFileKey) return _textMarker;
            return ends(name, ".tmp") ? _temporary : name == "manifest.bin" ? _textManifest : _textPart;
        }
        if (parts.Contains(FileKeyUtility.IndexEngine_VectorIndexFolderKey)) {
            return ends(name, ".tmp") ? _temporary : name == "manifest.bin" ? _vectorManifest : _vectorPart;
        }
        return null;
    }

    // the files of an index engine, told by the name alone
    static SystemFileType? ofEngine(string name) {
        if (ends(name, ".rebuild")) return _rebuildFlag;
        if (ends(name, ".corrupt")) return _corrupt;
        if (FileKeyUtility.IndexEngine_GenerationOf(name, FileKeyUtility.IndexEngine_NativeKvFileKey) > 0) return _kv;
        if (FileKeyUtility.IndexEngine_GenerationOf(name, "state.db") > 0) return _stateStore;
        if (name == FileKeyUtility.IndexEngine_FacetSetsFileKey) return _facets;
        return name is "native.embedding.cache.bin" or "native.ai.cache.bin" ? _aiCache : null;
    }

    // Relatude.Settings, and in it a folder for each database that has a short name
    static SystemFileType? ofSettings(string[] parts) {
        var name = parts[^1];
        if (parts.Length == 1 && name == "relatude.db.json") return _settings;
        if (name == "datamodel.json") return _sharedModel;
        return definition(parts, name) ?? (json(name) ? _customSettings : null);
    }

    static SystemFileType? definition(string[] parts, string name) {
        if (parts.Length < 2 || !json(name)) return null;
        return parts[^2] == FileKeyUtility.LogFolderName ? _logDefinition : parts[^2] == FileKeyUtility.GraphQLFolderName ? _graphQL : null;
    }

    static bool matches(string[] parts, string[] pattern) {
        if (parts.Length != pattern.Length) return false;
        for (var i = 0; i < parts.Length; i++) {
            var star = pattern[i].IndexOf('*');
            if (star < 0 ? parts[i] != pattern[i] : parts[i].Length < pattern[i].Length - 1 || !starts(parts[i], pattern[i][..star]) || !ends(parts[i], pattern[i][(star + 1)..])) return false;
        }
        return true;
    }

    static bool same(string part, string folder) => string.Equals(part, folder, StringComparison.OrdinalIgnoreCase);
    static bool json(string name) => ends(name, ".json");
    static bool starts(string name, string start) => name.StartsWith(start, StringComparison.Ordinal);
    static bool ends(string name, string end) => name.EndsWith(end, StringComparison.Ordinal);
    static bool between(string name, string start, string end) => name.Length > start.Length + end.Length && starts(name, start) && ends(name, end);
}
