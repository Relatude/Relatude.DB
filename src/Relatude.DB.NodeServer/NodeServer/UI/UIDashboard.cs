using System.Diagnostics;
using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.IO;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The landing page of one database: what it holds, what it is doing right now, and what is worth
/// noticing before anything else.
///
/// Split in two on purpose, because the two halves cost very different amounts:
///   - "dashboard.read" is the full picture and calls <see cref="IDataStore.GetInfoAsync"/>, which takes
///     the store's read lock to count every type, then lists the log, backup and state folders for
///     their sizes. Worth it when the page opens and once a minute, never on a fast timer;
///   - "dashboard.live" is what the page asks for every couple of seconds. It reads counters that
///     are already kept (see <see cref="StoreCounters"/>), the activity list and the queue depths,
///     and touches no file at all. The rate graph is built in the browser from the difference
///     between two of these, which is why the counters have to be cumulative and cheap rather than
///     pre-averaged.
/// </summary>
sealed class UIDashboard {
    readonly RelatudeDBServer _server;
    internal UIDashboard(RelatudeDBServer server) => _server = server;

    internal void Register(UICommands commands) {
        commands.Register("dashboard.read", async ctx => await full(ctx.Payload<StorePayload>().StoreId));
        commands.Register("dashboard.live", ctx => live(ctx.Payload<StorePayload>().StoreId));
        commands.Register("dashboard.clearCache", async ctx => await clearCache(ctx.Payload<StorePayload>().StoreId));
        commands.Register("dashboard.leases", ctx => leases(ctx.Payload<StorePayload>().StoreId));
        commands.Register("dashboard.breakLeases", ctx => breakLeases(ctx.Payload<BreakLeasesPayload>()));
    }

    NodeStoreContainer container(Guid storeId) {
        if (!_server.Containers.TryGetValue(storeId, out var c)) throw new Exception("Database not found. ");
        return c;
    }

    // ---- the whole picture, once ----

    async Task<object> full(Guid storeId) {
        var c = container(storeId);
        var settings = c.Settings;
        var state = c.StateName;
        if (c.Store == null || c.Store.State != DataStoreState.Open) {
            return new {
                Open = false,
                State = state,
                Name = string.IsNullOrEmpty(settings.Name) ? settings.Id.ToString() : settings.Name,
                StoreId = settings.Id,
                StartupError = startupError(c),
                Recovery = recovery(c),
                // a closed database still has files, and their size is the one thing worth showing
                // before anyone decides whether to open it
                Files = closedFileSizes(settings),
                Engines = engines(settings),
            };
        }
        var store = c.Store;
        var info = await store.Datastore.GetInfoAsync();
        var datamodel = store.Datastore.Datamodel;
        var types = buildTypes(datamodel, info.TypeCounts);
        return new {
            Open = true,
            State = state,
            Name = string.IsNullOrEmpty(settings.Name) ? settings.Id.ToString() : settings.Name,
            StoreId = settings.Id,
            StartupError = startupError(c),
            Recovery = recovery(c),
            // the numbers that do not move on their own: the shape of the database
            UptimeMs = info.UptimeMs,
            StartUpMs = info.StartUpMs,
            OpenedUtc = utc(info.InitiatedUtc),
            FirstChangeUtc = utc(info.LogFirstStateUtc),
            LastChangeUtc = utc(info.LogLastChange),
            Files = new {
                Database = info.LogFileSize,
                State = info.LogStateFileSize,
                Logs = info.LoggingFileSize,
                Backups = info.BackupFileSize,
                Secondary = info.SecondaryLogFileSize,
            },
            Datamodel = new {
                NodeTypes = info.DatamodelNodeTypeCount,
                Properties = info.DatamodelPropertyCount,
                Relations = info.DatamodelRelationCount,
                Indexes = info.DatamodelIndexCount,
            },
            Types = types,
            Sources = UIModelInfo.Sources(datamodel, settings),
            // what maintenance would find: the page says it, the Storage section does it
            Maintenance = new {
                ActionsNotInState = info.LogActionsNotItInStatefile,
                TruncatableActions = info.LogTruncatableActions,
                IndexesOutOfSync = info.NoIndexesOutOfSync,
                RunningRewrite = info.RunningRewriteFile,
            },
            Cache = new {
                NodeCacheSizePercentage = info.NodeCacheSizePercentage,
                info.NodeCacheHits,
                info.NodeCacheMisses,
                info.NodeCacheOverflows,
                SetCacheSizePercentage = info.SetCacheSizePercentage,
                info.SetCacheHits,
                info.SetCacheMisses,
                info.SetCacheOverflows,
                info.AggregateCacheCount,
                info.AggregateCacheHits,
                info.AggregateCacheMisses,
                info.AggregateCacheOverflows,
            },
            Engines = engines(settings),
            Ai = settings.AISettings == null ? null : new {
                Provider = string.IsNullOrEmpty(settings.AISettings.Name) ? settings.AISettings.TypeName : settings.AISettings.Name,
                settings.AISettings.EmbeddingModel,
            },
            RelationTypes = datamodel.Relations.Count,
        };
    }

    // ---- throwing the warm caches away ----

    /// <summary>
    /// Empties the node, result set and index caches of one database, which is what the page offers
    /// when a measurement should start from cold - and the only way to see what the caches are
    /// actually holding, since the store frees and compacts on its way out of
    /// <see cref="MaintenanceAction.ClearCache"/>. Two things follow that the page has to expect:
    /// the counters the activity graph is built from start over (drawn as a gap, never a negative
    /// rate), and the indexes warm again in the background, so the numbers keep moving afterwards.
    /// </summary>
    async Task<object> clearCache(Guid storeId) {
        var c = container(storeId);
        var store = c.Store ?? throw new Exception("The database must be open. ");
        if (store.State != DataStoreState.Open) throw new Exception("The database must be open. ");
        // read before, not after: after the clear there is nothing left to count
        var counters = store.Datastore.PeekCounters();
        var watch = Stopwatch.StartNew();
        var before = GC.GetTotalMemory(false);
        await store.MaintenanceAsync(MaintenanceAction.ClearCache);
        var after = GC.GetTotalMemory(false);
        watch.Stop();
        return new {
            EntriesCleared = (long)counters.NodeCacheCount + counters.SetCacheCount,
            // another thread allocating during the clear can leave this negative, which reads as
            // nonsense; nothing freed is the honest floor
            FreedBytes = Math.Max(0, before - after),
            ManagedBytes = after,
            ElapsedMs = watch.ElapsedMilliseconds,
        };
    }

    // ---- the moving parts, every couple of seconds ----

    object live(Guid storeId) {
        var c = container(storeId);
        var state = c.StateName;
        if (c.Store == null || c.Store.State != DataStoreState.Open) {
            // a database that is opening is the one worth watching most closely: it reports how far
            // the log replay has come, and its activities say what it is replaying
            object? opening = null;
            object[] busy = [];
            if (c.IsOpening) opening = openingProgress(c, out busy);
            return new {
                Open = false,
                State = state,
                SampledUtc = utc(DateTime.UtcNow),
                // the heap belongs to the server process, not to this database: worth reporting
                // even while it is closed, since the memory it used is only released gradually
                ManagedMemory = GC.GetTotalMemory(false),
                ProcessMemory = workingSet(),
                ProcessorTimeMs = processorTimeMs(),
                ProcessorCount = Environment.ProcessorCount,
                Opening = opening,
                Activities = busy,
            };
        }
        var datastore = c.Store.Datastore;
        var counters = datastore.PeekCounters();
        var status = datastore.GetStatus();
        var conversions = datastore.GetConversions();
        return new {
            Open = true,
            State = state,
            // the client turns the counters into rates, so it needs to know exactly when they were
            // read - not when the response happened to arrive
            SampledUtc = utc(DateTime.UtcNow),
            // memory is the server process, not this database - the graph says so, and the
            // "collect garbage" button next to it acts on the same process
            ManagedMemory = GC.GetTotalMemory(false),
            ProcessMemory = workingSet(),
            // cumulative, like the counters: the client turns two readings into a share of the cores
            ProcessorTimeMs = processorTimeMs(),
            ProcessorCount = Environment.ProcessorCount,
            counters.NodeCount,
            counters.RevisionCount,
            counters.EmbeddedNodeCount,
            counters.MarkedDeletedNodeCount,
            counters.RelationCount,
            counters.Queries,
            counters.Transactions,
            counters.Actions,
            counters.NodeReads,
            counters.NodeCacheCount,
            counters.NodeCacheSize,
            counters.SetCacheCount,
            counters.SetCacheSize,
            TasksQueued = counters.TasksQueued + counters.TasksQueuedPersisted,
            Cache = new {
                counters.NodeCacheHits,
                counters.NodeCacheMisses,
                counters.NodeCacheOverflows,
                counters.SetCacheHits,
                counters.SetCacheMisses,
                counters.SetCacheOverflows,
                counters.AggregateCacheCount,
                counters.AggregateCacheHits,
                counters.AggregateCacheMisses,
                counters.AggregateCacheOverflows,
            },
            Conversions = new { conversions.Running, conversions.Queued, conversions.Failed },
            Activities = activities(status),
            Io = IoSample(_server),
        };
    }

    internal static object IoSample(RelatudeDBServer server) {
        var report = server.GetIOActivity();
        return new {
            report.Total.Reads,
            report.Total.Writes,
            report.Total.BytesRead,
            report.Total.BytesWritten,
            Providers = report.Providers.Select(p => new {
                p.Id,
                p.Name,
                Type = p.Type.ToString(),
                p.Counters.Reads,
                p.Counters.Writes,
                p.Counters.BytesRead,
                p.Counters.BytesWritten,
            }).ToArray(),
        };
    }

    /// <summary>
    /// How far an open has come. Most of an open on a database with little to replay happens before
    /// the store exists at all - the model is loaded, the mappers built - so the step the container
    /// names is sent whatever the store can say; the percentage and the estimate only arrive once the
    /// store starts reading its state.
    /// </summary>
    static object openingProgress(NodeStoreContainer c, out object[] busy) {
        busy = [];
        int percentage = 0, remainingMs = 0;
        try {
            if (c.GetOpeningProgress() is DataStoreOpeningStatus progress) {
                percentage = progress.ProgressPercentage;
                // the store only estimates while it reads the log; afterwards the last estimate
                // would stand still for as long as the indexes take to finish, so it counts down
                if (progress.TimeRemainingMs > 0) {
                    var since = (DateTime.UtcNow - progress.MeasuredUtc).TotalMilliseconds;
                    remainingMs = (int)Math.Max(0, progress.TimeRemainingMs - since);
                }
            }
            if (c.GetOpeningActivity() is DataStoreStatus status) busy = activities(status);
        } catch { } // a store that finishes opening mid-call has nothing to report, not an error
        var sinceUtc = c.OpeningSinceUtc;
        return new {
            ProgressPercentage = percentage,
            TimeRemainingMs = remainingMs,
            TimeElapsedMs = sinceUtc is DateTime s ? (int)(DateTime.UtcNow - s).TotalMilliseconds : 0,
            // counted from here in the browser, so the clock moves between samples
            SinceUtc = utc(sinceUtc),
            Step = c.OpeningStep,
        };
    }

    // ---- pieces both halves use ----

    /// <summary>
    /// What the operating system has the process resident in memory, or 0 where it cannot be read.
    /// Sampled on the live cadence, so it must not throw and must not be expensive: this is a single
    /// counter read, unlike <see cref="GC.GetTotalMemory"/> with collection forced.
    /// </summary>
    static long workingSet() {
        try {
            return Environment.WorkingSet;
        } catch {
            return 0;
        }
    }
    /// <summary>CPU time the whole server process has used so far, on every core added together.</summary>
    static double processorTimeMs() {
        try {
            return System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
        } catch {
            return 0;
        }
    }

    static object[] activities(DataStoreStatus status) {
        var rows = new List<object>();
        void addDepthFirst(IEnumerable<ActivityBranch> branches, int depth) {
            foreach (var branch in branches) {
                var a = branch.Activity;
                rows.Add(new { a.Id, a.ParentId, Depth = depth, Category = a.Category.ToString(), a.Description, a.PercentageProgress });
                addDepthFirst(branch.Children, depth + 1);
            }
        }
        addDepthFirst(status.ActivityTree, 0);
        return [.. rows];
    }

    object? startupError(NodeStoreContainer c) {
        if (c.StartUpException == null) return null;
        return new {
            TimeUtc = utc(c.StartUpExceptionDateTimeUTC),
            c.StartUpException.Message,
            // "lease" lets the dashboard offer to break the leases on the database's blob storage
            HeldBy = findInChain<BlobLeasedException>(c.StartUpException) != null ? "lease"
                : FileOpenRetry.IsSharingViolation(c.StartUpException) ? "file" : null,
        };
    }

    static T? findInChain<T>(Exception? error) where T : Exception {
        while (error != null) {
            if (error is T match) return match;
            if (error is AggregateException aggregate && aggregate.InnerExceptions.Count > 0) {
                foreach (var inner in aggregate.InnerExceptions) {
                    if (findInChain<T>(inner) is T found) return found;
                }
            }
            error = error.InnerException;
        }
        return null;
    }

    // ---- leases on the database's blob storage ----

    // every Azure storage the database keeps files in, once each
    IEnumerable<(Guid IoId, string Name, AzureBlobIOProvider Io)> blobStorages(NodeStoreContainer c) {
        var s = c.Settings;
        Guid?[] ids = [s.IoDatabase, s.IoDatabaseSecondary, s.IoIndexes, s.IoLog, s.IoBackup, .. (s.FileStoreSettings ?? []).Select(f => (Guid?)f.IoProviderId)];
        foreach (var id in ids.OfType<Guid>().Where(id => id != Guid.Empty).Distinct()) {
            IIOProvider? io = null;
            try { _server.TryGetIO(id, out io); } catch { } // a storage that cannot be built has no leases to show
            if (io is not AzureBlobIOProvider azure) continue;
            var name = s.IOSettings?.FirstOrDefault(i => i.Id == id)?.Name;
            yield return (id, string.IsNullOrEmpty(name) ? id.ToString() : name, azure);
        }
    }

    object leases(Guid storeId) {
        var c = container(storeId);
        var blocked = findInChain<BlobLeasedException>(c.StartUpException);
        var list = new List<object>();
        foreach (var (ioId, name, azure) in blobStorages(c)) {
            foreach (var lease in azure.GetLeasedFiles()) {
                list.Add(new { IoId = ioId, Storage = name, lease.Key, lease.State, lease.Infinite, lease.HeldHere });
            }
        }
        return new { Open = c.IsOpenOrOpening(), BlockedBy = blocked?.BlobName, Leases = list };
    }

    // breaks the leases asked for, never the ones this server holds itself, and opens the database again
    object breakLeases(BreakLeasesPayload p) {
        var c = container(p.StoreId);
        if (c.IsOpenOrOpening()) throw new Exception("The database is open, or opening: its leases are its own. ");
        int broken = 0, skipped = 0;
        var errors = new List<string>();
        var storages = blobStorages(c).ToDictionary(s => s.IoId);
        foreach (var group in p.Leases.GroupBy(l => l.IoId)) {
            if (!storages.TryGetValue(group.Key, out var storage)) {
                errors.Add("Storage " + group.Key + " is not a blob storage of this database. ");
                continue;
            }
            var result = storage.Io.BreakLeases(group.Select(l => l.Key));
            broken += result.Broken;
            skipped += result.Skipped;
            errors.AddRange(result.Errors);
        }
        var name = string.IsNullOrEmpty(c.Settings.Name) ? c.Settings.Id.ToString() : c.Settings.Name;
        _server.Log("Broke " + broken + " lease(s) on the blob storage of \"" + name + "\" from the admin UI"
            + (errors.Count > 0 ? ", " + errors.Count + " could not be broken" : "") + ".");
        var opening = false;
        if (p.Open && !_server.IsShuttingDown && errors.Count == 0) {
            opening = true;
            _ = Task.Run(() => {
                try { c.Open(); } catch { } // the dashboard shows what stopped it, as for any other open
            });
        }
        return new { Broken = broken, Skipped = skipped, Errors = errors, Opening = opening };
    }

    object? recovery(NodeStoreContainer c) {
        var scheduled = _server.GetScheduledRecovery(c.Settings.Id);
        if (scheduled == null) return null;
        return new {
            DueUtc = utc(scheduled.DueUtc),
            Step = scheduled.Step.ToString(),
            scheduled.Incident,
            scheduled.Incidents,
            scheduled.WaitingForRelease,
        };
    }

    /// <summary>The engines actually behind this database, named as one line each: which ones are in
    /// use is a setting, but it is the first thing to check when something behaves unexpectedly.</summary>
    static object engines(Settings.NodeStoreContainerSettings settings) {
        var local = settings.LocalSettings;
        return new {
            TextIndex = local == null ? "-" : describe(local.DefaultTextEngine),
            ValueIndex = local == null ? "-" : describe(local.DefaultValueEngine),
            Queue = local?.PersistedQueueStoreEngine.ToString() ?? "-",
            // semantic indexes only exist with an AI provider; null reads as "off" in the UI
            SemanticIndex = settings.AISettings == null || local == null ? null : describe(local.DefaultVectorEngine),
        };
        // the default engine of a kind, or the memory index when the default names none
        static string describe(IndexEngineSettings? engine) => engine == null ? "Memory" : engine.ToString();
    }

    /// <summary>What the files take while the database is closed, read straight off the providers.</summary>
    object closedFileSizes(Settings.NodeStoreContainerSettings settings) {
        long database = 0, state = 0, backups = 0, secondary = 0;
        try {
            if (settings.IoDatabase is Guid dbIoId && dbIoId != Guid.Empty) {
                var io = _server.GetIO(dbIoId);
                foreach (var key in FileKeyUtility.WAL_GetAllFileKeys(io)) database += io.GetFileSizeOrZeroIfUnknown(key);
            }
            var indexIoId = settings.IoIndexes is Guid indexes && indexes != Guid.Empty ? indexes : settings.IoDatabase;
            if (indexIoId is Guid stateIoId && stateIoId != Guid.Empty) {
                var io = _server.GetIO(stateIoId);
                foreach (var key in FileKeyUtility.State_GetAllFileKeys(io)) state += io.GetFileSizeOrZeroIfUnknown(key);
            }
            var backupIoId = settings.IoBackup is Guid backup && backup != Guid.Empty ? backup : settings.IoDatabase;
            if (backupIoId is Guid id && id != Guid.Empty) {
                var io = _server.GetIO(id);
                foreach (var key in FileKeyUtility.WAL_GetAllBackUpFileKeys(io)) backups += io.GetFileSizeOrZeroIfUnknown(key);
            }
            var secondaryIoId = settings.IoDatabaseSecondary is Guid second && second != Guid.Empty ? second : settings.IoDatabase;
            if (settings.LocalSettings?.SecondaryBackupLog == true && secondaryIoId is Guid secondId && secondId != Guid.Empty) {
                secondary = _server.GetIO(secondId).GetFileSizeOrZeroIfUnknown(FileKeyUtility.WAL_GetSecondaryFileKey());
            }
        } catch { } // a provider that cannot be reached must not stop the page from rendering
        return new { Database = database, State = state, Logs = 0L, Backups = backups, Secondary = secondary };
    }

    // the full name carries the namespace, which is the same for every type of one datamodel and
    // only crowds the column; the full name is still sent, for the title
    /// <summary>
    /// What the database holds, per node type, both ways of counting it: <c>Count</c> is the nodes
    /// whose own type this is, <c>CountAll</c> those plus every node of a type below it. The two
    /// answer different questions - which types the data actually is, and how much lives under an
    /// abstraction - and the difference is the whole point of the panel's "include inherited" switch:
    /// an interface or an abstract base has no nodes of its own and would otherwise never appear,
    /// while with inheritance counted in a parent and its children each count the same nodes, so the
    /// two must never be mixed in one picture.
    ///
    /// The counts come from the store's per-type tallies (a lookup, not a scan); the sums are walked
    /// over the model's precomputed descendant sets. The whole list is sent - a few dozen entries at
    /// most - and how many of them to show is the page's decision, not this one's.
    /// </summary>
    static object[] buildTypes(Datamodels.Datamodel datamodel, Dictionary<string, int> counts) {
        var rows = new List<(Datamodels.NodeTypeModel Type, int Own, long All)>();
        foreach (var t in datamodel.NodeTypes.Values) {
            if (t.Id == Datamodels.NodeConstants.BaseNodeTypeId) continue; // every node at once: a total, not a type
            if (t.IsInnerNode) continue; // lives inside another node's property and is not counted on its own
            counts.TryGetValue(t.FullName, out var own);
            long all = 0;
            foreach (var d in t.ThisAndDescendingTypes.Values) {
                if (counts.TryGetValue(d.FullName, out var c)) all += c;
            }
            if (own == 0 && all == 0) continue; // a type with nothing in it either way
            rows.Add((t, own, all));
        }
        return [.. rows
            .OrderByDescending(r => r.All)
            .ThenByDescending(r => r.Own)
            .ThenBy(r => r.Type.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(r => (object)new {
                r.Type.Id,
                Name = r.Type.CodeName,
                Full = r.Type.FullName,
                Count = r.Own,
                CountAll = r.All,
                Kind = r.Type.ModelType.ToString(),
                Icon = datamodel.GetIcon(r.Type),
                r.Type.IsInterface,
                SourceId = r.Type.DatamodelSourceId,
                // who this type is under: with inheritance counted in, a parent and its children
                // count the same nodes, so a picture of shares has to drop whatever already sits
                // inside something else it is showing
                Parents = r.Type.Parents.Where(p => p != Datamodels.NodeConstants.BaseNodeTypeId).ToArray(),
            })];
    }

    static string? utc(DateTime? value) {
        if (value is not DateTime v) return null;
        return DateTime.SpecifyKind(v, DateTimeKind.Utc).ToString("o");
    }

    sealed record StorePayload(Guid StoreId);
    sealed record LeaseKey(Guid IoId, string Key);
    sealed record BreakLeasesPayload(Guid StoreId, LeaseKey[] Leases, bool Open);
}
