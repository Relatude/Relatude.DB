using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.NodeServer.Settings;
using Relatude.DB.Tasks;
using System.Text.Json;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The background work of one database: text indexing, semantic indexing and log rewrites, all of
/// which happen off the transaction that caused them.
///
/// A database has two queues and they are not interchangeable, so the page shows both rather than a
/// single total: <see cref="IDataStore.TaskQueue"/> holds the task types that are cheap to lose and
/// keeps them in memory only, while <see cref="IDataStore.TaskQueuePersisted"/> holds the ones that
/// have to survive a restart (its own engine - native file or sqlite - is a setting). Which queue a
/// task lands in is decided by its runner's PersistToDisk, never by the caller, which is why the type
/// list says where each type goes.
///
/// The controls are the ones an operator actually needs when something has gone wrong: put a failed
/// batch back in line, cancel one that should not run, delete what is finished with, and turn the
/// whole queue's share of the machine up or down while a backlog drains.
/// </summary>
sealed class UITasks {
    const int maxPageSize = 500;
    // Only these two are safe to set from outside: anything else would either stand for work that
    // never happened (Completed) or hand a batch to a runner that is not holding it (Running).
    static readonly BatchState[] settableStates = [BatchState.Pending, BatchState.Cancelled];

    readonly RelatudeDBServer _server;
    readonly UISettings _settings;
    internal UITasks(RelatudeDBServer server, UISettings settings) {
        _server = server;
        _settings = settings;
    }
    const string speedPath = "LocalSettings.TaskQueueSpeed";

    internal void Register(UICommands commands) {
        commands.Register("tasks.read", ctx => tasks(ctx.Payload<TasksPayload>()));
        commands.Register("tasks.setState", ctx => setState(ctx.Payload<TasksStatePayload>()));
        commands.Register("tasks.delete", ctx => delete(ctx.Payload<TasksDeletePayload>()));
        commands.Register("tasks.clear", ctx => clear(ctx.Payload<TasksClearPayload>()));
        commands.Register("tasks.throttle", ctx => throttle(ctx.Payload<TasksThrottlePayload>()));
    }

    // ---- the page ----

    object tasks(TasksPayload p) {
        var c = container(p.StoreId);
        var state = c.StateName;
        if (!c.IsOpen()) {
            // the queues live in the open store: a closed database has a queue file on disk, but
            // nothing that can read it, and saying so beats an empty table that looks like "no work"
            return new { Open = false, State = state, Queues = Array.Empty<object>(), Types = Array.Empty<object>(), Batches = Array.Empty<object>(), Total = 0 };
        }
        var store = c.Store!.Datastore;
        var queuesById = new Dictionary<string, TaskQueue> { [memoryId] = store.TaskQueue };
        if (store.TaskQueuePersisted != null) queuesById[persistedId] = store.TaskQueuePersisted;
        // the page lists one queue or both; a queue asked for that this database does not have is skipped
        var wanted = (p.Queues is { Length: > 0 } ? p.Queues : [p.Queue ?? memoryId]).Where(queuesById.ContainsKey).Distinct().ToArray();
        if (wanted.Length == 0) wanted = [memoryId];
        var states = parseStates(p.States);
        var typeIds = p.TypeIds ?? [];
        var pageSize = Math.Clamp(p.PageSize, 1, maxPageSize);
        var page = Math.Max(0, p.Page);
        (BatchMetaWithCount batch, string queue)[] batches;
        int total;
        if (wanted.Length == 1) {
            var selected = queuesById[wanted[0]];
            var metas = selected.GetBatchMeta(states, typeIds, [], page, pageSize, out total);
            // a page past the end of a queue that drained while it was being looked at reads as empty,
            // which is indistinguishable from "nothing here": step back to the last page that exists
            if (metas.Length == 0 && total > 0 && page > 0) {
                page = Math.Max(0, (total - 1) / pageSize);
                metas = selected.GetBatchMeta(states, typeIds, [], page, pageSize, out total);
            }
            batches = [.. metas.Select(b => (b, wanted[0]))];
        } else {
            // both queues as one list, newest first. The merged page's batches all sit within the
            // newest (page + 1) * pageSize of each queue, so that much is asked of each and the page
            // is cut from the merge - exact, at a cost that grows with the page number, which is fine
            // for a list nobody reads far into
            var merged = new List<(BatchMetaWithCount batch, string queue)>();
            total = 0;
            foreach (var id in wanted) {
                var metas = queuesById[id].GetBatchMeta(states, typeIds, [], 0, (page + 1) * pageSize, out var count);
                total += count;
                merged.AddRange(metas.Select(b => (b, id)));
            }
            if (page * pageSize >= total && total > 0) page = Math.Max(0, (total - 1) / pageSize);
            batches = [.. merged.OrderByDescending(x => x.batch.CreatedUtc).Skip(page * pageSize).Take(pageSize)];
        }
        return new {
            Open = true,
            State = state,
            Throttle = store.TaskQueueThrottle,
            // the slider saves the speed as a setting; one decided by appsettings or the application's code
            // is not the slider's to change, and it says by what
            ThrottleLockedBy = _server.DecidedOutsideTheSettingsFiles(SettingsOverlay.OverridePath(p.StoreId, speedPath)),
            Queues = new[] {
                queueInfo(memoryId, "In memory", store.TaskQueue, null),
                // named by the setting rather than by the class behind it: "Native" is what the
                // settings page calls it, and the class is the same one for two of the three choices
                store.TaskQueuePersisted == null ? null : queueInfo(persistedId, "Persisted", store.TaskQueuePersisted, c.Settings.LocalSettings?.PersistedQueueStoreEngine.ToString() ?? "-"),
            }.Where(q => q != null),
            Types = store.TaskQueue.Runners
                .OrderBy(r => r.TaskTypeId)
                .Select(r => {
                    // the queue the type lands in, which is the one running its batches
                    var queue = r.PersistToDisk && store.TaskQueuePersisted != null ? store.TaskQueuePersisted : store.TaskQueue;
                    var limit = TaskQueue.ConcurrencyLimitOf(r);
                    return new {
                        Id = r.TaskTypeId,
                        Name = TaskTypeName(r.TaskTypeId),
                        Priority = r.Priority.ToString(),
                        Queue = r.PersistToDisk ? persistedId : memoryId,
                        MaxTasksPerBatch = r.MaxTaskCountPerBatch,
                        // both explain why finished batches are not in the list: most types are deleted
                        // the moment they succeed, and the rest are swept once they are old enough
                        r.DeleteOnSuccess,
                        RetentionMs = finiteMs(r.GetMaximumAgeInQueuePerState(BatchState.Completed)),
                        RestartOnStartup = r.RestartTaskBatchesOnStartupThatStartedButNeverFailedOrCompleted,
                        // how many batches of the type run at once: the number in force, what the runner
                        // asks for on its own, whether a setting decides it, and the most it can be
                        Concurrency = queue.ConcurrencyOf(r),
                        DefaultConcurrency = Math.Clamp(r.MaxConcurrency, 1, limit),
                        ConcurrencyLimit = limit,
                        ConcurrencySet = queue.ConfiguredConcurrencyOf(r) != null,
                        Running = queue.RunningCount(r.TaskTypeId),
                    };
                }),
            Queue = wanted.Length == 1 ? wanted[0] : "both",
            QueuesShown = wanted,
            Batches = batches.Select(x => new {
                x.batch.BatchId,
                Queue = x.queue,
                TypeId = x.batch.TaskTypeId,
                Type = TaskTypeName(x.batch.TaskTypeId),
                State = x.batch.State.ToString(),
                Priority = x.batch.Priority.ToString(),
                x.batch.TaskCount,
                CreatedUtc = utc(x.batch.CreatedUtc),
                CompletedUtc = utc(x.batch.Completed),
                x.batch.GroupKey,
                Detail = detailOf(store, x.batch),
                x.batch.ErrorType,
                x.batch.ErrorMessage,
            }),
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    object queueInfo(string id, string label, TaskQueue queue, string? engine) {
        var batchCounts = queue.BatchCountsPerState().ToDictionary(kv => kv.Key, kv => kv.Value);
        var taskCounts = queue.TaskCountsPerState().ToDictionary(kv => kv.Key, kv => kv.Value);
        return new {
            Id = id,
            Label = label,
            // the persisted queue's engine is a setting and the first thing to check when a restart
            // did not keep what it should have; the memory queue has no choice to report
            Engine = engine,
            Persisted = engine != null,
            Counts = batchCounts.Keys.Union(taskCounts.Keys)
                .OrderBy(s => (int)s)
                .Select(s => new {
                    State = s.ToString(),
                    Batches = batchCounts.TryGetValue(s, out var b) ? b : 0,
                    Tasks = taskCounts.TryGetValue(s, out var t) ? t : 0,
                }),
            // only ever an estimate, and only once the queue has been running long enough to have a
            // rate to extrapolate from - null the rest of the time rather than a made-up number
            EstimatedEmptyMs = finiteMs(queue.EstimateDurationUntilEmpty()),
        };
    }

    // ---- the controls ----

    object setState(TasksStatePayload p) {
        var queue = selectQueue(p.StoreId, p.Queue);
        var state = parseState(p.State);
        if (!settableStates.Contains(state)) throw new Exception("A batch can only be set to " + string.Join(" or ", settableStates) + ". ");
        if (p.BatchIds.Length == 0) return new { Changed = 0 };
        queue.SetState(p.BatchIds, state);
        return new { Changed = p.BatchIds.Length };
    }

    object delete(TasksDeletePayload p) {
        var queue = selectQueue(p.StoreId, p.Queue);
        if (p.BatchIds.Length == 0) return new { Deleted = 0 };
        queue.DeleteById(p.BatchIds);
        return new { Deleted = p.BatchIds.Length };
    }

    /// <summary>
    /// Deletes by state and type rather than by id, so "clear everything that failed" stays one call
    /// however long the list is. Both filters empty deletes the whole queue - the caller says so by
    /// sending nothing, and the page asks before it does.
    /// </summary>
    object clear(TasksClearPayload p) {
        var queue = selectQueue(p.StoreId, p.Queue);
        queue.DeleteByStateOrType(parseStates(p.States), p.TypeIds ?? []);
        return new { Done = true };
    }

    /// <summary>
    /// The Speed slider: saved as the database's setting (on THIS SERVER, like every change made in the admin
    /// UI), which the queues follow at once. Refused, with the reason, when configuration or the application's
    /// code decides the setting.
    /// </summary>
    object throttle(TasksThrottlePayload p) {
        var store = openStore(p.StoreId);
        var speed = Math.Clamp(p.Throttle, 0, 100);
        var rejected = _settings.SaveDatabaseValues(p.StoreId, new() { [speedPath] = JsonSerializer.SerializeToElement(speed) });
        if (rejected.Count > 0) throw new Exception(rejected[0].Reason);
        // the scheduler takes the saved speed up on its own, and reports back what it actually took
        return new { Throttle = store.TaskQueueThrottle };
    }

    // ---- pieces ----

    const string memoryId = "memory";
    const string persistedId = "persisted";

    NodeStoreContainer container(Guid storeId) {
        if (!_server.Containers.TryGetValue(storeId, out var c)) throw new Exception("Database not found. ");
        return c;
    }

    IDataStore openStore(Guid storeId) {
        var c = container(storeId);
        if (!c.IsOpen()) throw new Exception("The database must be open. ");
        return c.Store!.Datastore;
    }

    TaskQueue selectQueue(Guid storeId, string? queueId) {
        var store = openStore(storeId);
        if (queueId != persistedId) return store.TaskQueue;
        return store.TaskQueuePersisted ?? throw new Exception("This database has no persisted queue. ");
    }

    static BatchState[] parseStates(string[]? values) {
        if (values == null || values.Length == 0) return [];
        return [.. values.Select(parseState)];
    }

    static BatchState parseState(string value) {
        return Enum.TryParse<BatchState>(value, true, out var state) ? state : throw new Exception("Unknown task state: " + value + ". ");
    }

    /// <summary>What a batch is about beyond its type, where the type alone says little: a run of a job is
    /// one batch, queued under the run's id, and the job's name - with its schedule's, when that
    /// is another - is what tells two of them apart.</summary>
    static string? detailOf(IDataStore store, BatchMetaWithCount batch) {
        if (batch.TaskTypeId != typeof(RunJob).FullName) return null;
        var run = store.Jobs.FindRunByGroupKey(batch.GroupKey);
        if (run == null) return null;
        return run.ScheduleName != null && !string.Equals(run.ScheduleName, run.JobName, StringComparison.OrdinalIgnoreCase) ? run.JobName + " · " + run.ScheduleName : run.JobName;
    }

    /// <summary>The type name without its namespace, spaced out: "TextIndexTask" reads as "Text index task".</summary>
    internal static string TaskTypeName(string typeId) {
        var index = typeId.LastIndexOf('.');
        var name = index > -1 && index < typeId.Length - 1 ? typeId[(index + 1)..] : typeId;
        return name.Decamelize();
    }

    /// <summary>TimeSpan.MaxValue is how a runner says "kept forever"; it is not a number to show.</summary>
    static double? finiteMs(TimeSpan? value) {
        if (value is not TimeSpan v || v == TimeSpan.MaxValue || v == Timeout.InfiniteTimeSpan) return null;
        return v.TotalMilliseconds;
    }

    static string? utc(DateTime? value) {
        if (value is not DateTime v) return null;
        return DateTime.SpecifyKind(v, DateTimeKind.Utc).ToString("o");
    }

    /// <summary>Queues names the queues to list (one or both); Queue is the older single-queue form.</summary>
    sealed record TasksPayload(Guid StoreId, string? Queue, string[]? Queues, string[]? States, string[]? TypeIds, int Page = 0, int PageSize = 50);
    sealed record TasksStatePayload(Guid StoreId, string? Queue, Guid[] BatchIds, string State);
    sealed record TasksDeletePayload(Guid StoreId, string? Queue, Guid[] BatchIds);
    sealed record TasksClearPayload(Guid StoreId, string? Queue, string[]? States, string[]? TypeIds);
    sealed record TasksThrottlePayload(Guid StoreId, int Throttle);
}
