using Relatude.DB.AI;
using Relatude.DB.DataStores;
using Relatude.DB.NodeServer.Settings;
using Relatude.DB.Tasks;
using Relatude.DB.Tasks.TextIndexing;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The settings sections of the admin UI, both of them: the server's own settings and the settings
/// of one database. The two differ only in which catalog they run over and which object the paths
/// are resolved against, so they share everything below.
///
/// Three things are reported for every setting beyond its value, because all three change what a
/// reader should do with it:
///   - what it does, from <see cref="SettingsCatalog"/>;
///   - whether it still holds its default, from the settings class itself;
///   - whether configuration (appsettings.json, environment variables, user secrets) decides it, in
///     which case it cannot be edited here at all - the overlay would win at the next start and the
///     file would keep its own value regardless. Such a setting is shown, marked, and locked.
///
/// A group may edit a collection instead of a fixed set of settings (storage providers, file stores).
/// Its elements are addressed by Id, so their fields are ordinary settings on longer paths and carry
/// all three marks too; only adding and removing need commands of their own.
///
/// Saving writes to relatude.db.overrides.json, not relatude.db.json (see
/// <see cref="SettingsOverridesFile"/>), so every setting also says whether that file holds it and
/// what relatude.db.json has. Moving entries from one file to the other, or dropping them, is in
/// UISettingsOverrides.cs, and a save that goes straight to relatude.db.json in UISettingsProject.cs. The warning about secrets kept in relatude.db.json is in UISettingsSecrets.cs.
/// </summary>
sealed partial class UISettings {
    readonly RelatudeDBServer _server;
    readonly object _saveLock = new();
    internal UISettings(RelatudeDBServer server) => _server = server;

    internal void Register(UICommands commands) {
        commands.Register("settings.server", ctx => buildServer());
        commands.Register("settings.serverSave", ctx => saveServer(ctx.Payload<SaveServerSettingsPayload>()));
        commands.Register("settings.db", ctx => buildDatabase(ctx.Payload<DatabaseSettingsPayload>().StoreId));
        commands.Register("settings.dbSave", ctx => saveDatabase(ctx.Payload<SaveDatabaseSettingsPayload>()));
        commands.Register("settings.dbListAdd", ctx => listAdd(ctx.Payload<ListAddPayload>()));
        commands.Register("settings.dbListRemove", ctx => listRemove(ctx.Payload<ListItemPayload>()));
        commands.Register("settings.aiModels", ctx => aiModels(ctx.Payload<AiModelsPayload>()));
        registerOverrides(commands);
        registerSecrets(commands);
        registerCustom(commands);
        registerExport(commands);
    }

    // ---- the models an AI service publishes ----

    /// <summary>
    /// What the two model fields in the AI group offer, asked for on its own rather than built with
    /// the page: only one kind of provider publishes a list, the page has to follow the provider
    /// type as it is edited rather than as it was saved, and an unreachable service must cost the
    /// settings page nothing. An unknown provider type answers with two empty lists.
    ///
    /// <para>The page asks each time one of the two drop-downs is opened, so the list is always the
    /// service's current one; nothing is cached here. Opening a drop-down is one request to a route
    /// that costs the service nothing.</para>
    ///
    /// <para>A failure is reported in <c>Error</c> rather than thrown: the fields still work, and
    /// "the list could not be fetched" is something to say beside them, not instead of them.</para>
    /// </summary>
    static async Task<object?> aiModels(AiModelsPayload payload) {
        if (!RelatudeServicesAIProvider.IsProviderName(payload.TypeName)) return new { Embeddings = Array.Empty<object>(), Completions = Array.Empty<object>(), Error = (string?)null };
        try {
            var models = await RelatudeServicesAIProvider.GetAvailableModelsAsync(payload.ServiceUrl);
            return new { Embeddings = modelChoices(models.EmbeddingModels), Completions = modelChoices(models.CompletionModels), Error = (string?)null };
        } catch (Exception ex) {
            return new { Embeddings = Array.Empty<object>(), Completions = Array.Empty<object>(), Error = ex.Message };
        }
    }

    static object[] modelChoices(string[] models) => [.. models.Select(m => new { Value = m, Label = m })];

    // ---- reading ----

    object buildServer() {
        var settings = _server.Settings;
        return new {
            Scope = "server",
            Title = string.IsNullOrEmpty(settings.Name) ? "Server" : settings.Name,
            SettingsFile = _server.SettingsFileDisplay,
            ConfigSection = _server.ConfigurationOverlay?.SectionName,
            Overrides = overridesSummary(),
            SecretsInFile = secretsInSettingsFile(null),
            Sections = buildSections(SettingsCatalog.Server, settings, containerId: null),
            Pickers = new {
                Databases = _server.GetContainers().Select(c => new {
                    Value = c.Settings.Id.ToString(),
                    Label = string.IsNullOrEmpty(c.Settings.Name) ? c.Settings.Id.ToString() : c.Settings.Name,
                }),
            },
        };
    }

    object buildDatabase(Guid storeId) {
        var container = getContainer(storeId);
        var settings = container.Settings;
        var ioById = (settings.IOSettings ?? []).ToDictionary(io => io.Id);
        return new {
            Scope = "database",
            StoreId = settings.Id,
            Title = string.IsNullOrEmpty(settings.Name) ? settings.Id.ToString() : settings.Name,
            State = container.StateName,
            IsOpen = container.IsOpenOrOpening(),
            SettingsFile = _server.SettingsFileDisplay,
            ConfigSection = _server.ConfigurationOverlay?.SectionName,
            Overrides = overridesSummary(),
            SecretsInFile = secretsInSettingsFile(storeId),
            Sections = buildSections(SettingsCatalog.Database, settings, storeId),
            Pickers = new {
                IoProviders = (settings.IOSettings ?? []).Select(io => new {
                    Value = io.Id.ToString(),
                    Label = string.IsNullOrEmpty(io.Name) ? io.IOType.ToString() : io.Name,
                    Hint = io.IOType == IOTypes.LocalDisk ? io.Path : io.IOType.ToString(),
                }),
                FileStores = (settings.FileStoreSettings ?? []).Select(fs => new {
                    Value = fs.Id.ToString(),
                    Label = ioById.TryGetValue(fs.IoProviderId, out var io) && !string.IsNullOrEmpty(io.Name)
                        ? io.Name + " · " + fs.StoreType
                        : fs.StoreType + " · " + fs.Id,
                    Hint = (string?)fs.StoreType.ToString(),
                }),
                Cultures = cultures(),
                ValueIndexes = indexEnginePicker(settings.LocalSettings?.ValueIndexes),
                TextIndexes = indexEnginePicker(settings.LocalSettings?.TextIndexes),
                VectorIndexes = indexEnginePicker(settings.LocalSettings?.VectorIndexes),
                TaskTypes = taskTypePicker(container),
                Jobs = JobPicker(container),
            },
        };
    }

    /// <summary>
    /// The kinds of task an entry of <see cref="SettingsLocal.TaskConcurrency"/> can name: the runners
    /// of the open database, less those that can never run beside themselves - a log rewrite - since a
    /// number set for one would change nothing. A closed database has no runners to ask, so the
    /// built-in kinds it would have stand in; a kind application code registers is only listed while
    /// the database is open, and one already named in an entry is shown as it is either way.
    /// </summary>
    static object[] taskTypePicker(NodeStoreContainer container) {
        var runners = container.IsOpen() ? container.Store?.Datastore.TaskQueue.Runners : null;
        if (runners != null) {
            return [.. runners
                .Where(r => TaskQueue.ConcurrencyLimitOf(r) > 1)
                .OrderBy(r => r.TaskTypeId, StringComparer.Ordinal)
                .Select(r => {
                    var byDefault = Math.Clamp(r.MaxConcurrency, 1, TaskQueue.ConcurrencyLimitOf(r));
                    return (object)new {
                        Value = r.TaskTypeId,
                        Label = UITasks.TaskTypeName(r.TaskTypeId),
                        Hint = (byDefault == 1 ? "one at a time" : byDefault + " at once") + " unless set here",
                    };
                })];
        }
        Type[] builtIn = container.Settings.AISettings == null ? [typeof(TextIndexTask)] : [typeof(SemanticIndexTask), typeof(TextIndexTask)];
        return [.. builtIn.Select(t => (object)new { Value = t.FullName!, Label = UITasks.TaskTypeName(t.FullName!), Hint = (string?)null })];
    }

    /// <summary>
    /// The jobs a schedule can name: the jobs of the open database, its own and the ones the
    /// application registered. A closed database has none to ask, and the field is plain text until it
    /// opens - a task registered by the application may not exist anywhere else.
    /// </summary>
    internal static object[] JobPicker(NodeStoreContainer container) {
        var tasks = container.IsOpen() ? container.Store?.Datastore.Jobs.All : null;
        if (tasks == null) return [];
        return [.. tasks.Select(t => (object)new { Value = t.Name, Label = t.Name, Hint = (string?)(t.BuiltIn ? "built in" : "registered by the application") })];
    }

    // the memory index comes first, under the id that means it, so a default of Guid.Empty is a named
    // choice rather than an unknown value; the short id tells two engines of the same kind apart
    static object[] indexEnginePicker(IndexEngineSettings[]? engines) {
        return [
            new { Value = Guid.Empty.ToString(), Label = "Memory", Hint = "in RAM, rebuilt from the log at every open" },
            .. (engines ?? []).Select(e => new {
                Value = e.Id.ToString(),
                Label = (e.TypeName ?? "?") + " · " + e.MaxMemoryUsageInMb + " MB",
                Hint = e.Id.ToString("N")[..8],
            }),
        ];
    }

    object[] buildSections(SettingSectionDefinition[] catalog, object root, Guid? containerId) {
        var rootType = root.GetType();
        var context = new LookupContext(SettingsOverridesFile.ToJson(_server.Settings), _server.OverridesFile);
        return [.. catalog.Select(section => (object)new {
            section.Id,
            section.Title,
            section.Icon,
            Groups = section.Groups.Select(group => new {
                group.Id,
                group.Title,
                group.Help,
                Settings = group.Settings.Select(definition => buildSetting(definition, rootType, root, containerId, "", context)).ToArray(),
                List = group.List == null ? null : buildList(group.List, rootType, root, containerId, context),
            }).ToArray(),
        })];
    }

    object buildList(SettingListDefinition list, Type rootType, object root, Guid? containerId, LookupContext context) {
        // configuration can append to an array but never remove from one, so a list the overlay has
        // touched is not one this page can be trusted to edit - nor one the application's code sets
        var listPath = SettingsOverlay.OverridePath(containerId, list.Path);
        var locked = _server.DecidedOutsideTheSettingsFiles(listPath) != null;
        var file = _server.OverridesFile;
        return new {
            list.Path,
            list.ItemName,
            list.LabelField,
            list.EmptyHelp,
            Locked = locked,
            // elements removed here are gone from the page but still in relatude.db.json: said under
            // the list, so the removal can be found again and moved there or taken back
            RemovedHere = file == null ? [] : file.RemovedFrom(listPath)
                .Select(e => elementLabel(list, file.FileValue(e.Path) as JsonObject, e.Path)).ToArray(),
            Items = elements(root, list.Path).Select(item => {
                var id = idOf(item);
                var prefix = list.Path + "[" + id + "].";
                var usage = describeUsage(list.Path, id, containerId);
                return new {
                    Id = id,
                    Settings = list.Fields.Select(field => buildSetting(field, rootType, root, containerId, prefix, context)).ToArray(),
                    usage.UsedBy,
                    Removable = !locked && usage.Blocking.Length == 0,
                    usage.Blocking,
                    usage.RemoveWarning,
                    // a list relatude.db.json does not have at all is saved whole, not element by element: every
                    // element of it is then one added here
                    AddedHere = file != null && (file.IsAdded(SettingsOverlay.OverridePath(containerId, list.Path + "[" + id + "]")) || file.ValueEntryFor(listPath) != null),
                    Entry = entryView(SettingsOverlay.OverridePath(containerId, list.Path + "[" + id + "]"), context),
                };
            }).ToArray(),
        };
    }

    object buildSetting(SettingDefinition definition, Type rootType, object root, Guid? containerId, string prefix, LookupContext context) {
        var path = prefix + definition.Path;
        JsonNode? configured = null;
        var overlay = _server.ConfigurationOverlay;
        var fullPath = SettingsOverlay.OverridePath(containerId, path);
        var overridden = overlay != null && overlay.IsOverridden(fullPath, out configured);
        var codeSet = !overridden && _server.IsSetByCode(fullPath);
        var file = _server.OverridesFile;
        var inOverrides = file?.ValueEntryFor(fullPath) != null;
        var decidedElsewhere = overridden || codeSet;
        return settingView(definition, rootType, root, prefix, new SettingMarks(overridden, configured, codeSet, inOverrides,
            inOverrides || decidedElsewhere ? file?.FileValue(fullPath) : null,
            entryView(fullPath, context), decidedElsewhere ? valueIn(file?.EntryHolding(fullPath), fullPath) : null));
    }

    /// <summary>Where a setting's value comes from, beside the value itself: whether configuration decides
    /// it and to what, whether the application's code does, whether it was changed here and what the
    /// project's file has under it, the entry it is in, and what was saved here under a value decided elsewhere.</summary>
    sealed record SettingMarks(bool Overridden, JsonNode? Configured, bool CodeSet, bool InOverrides, JsonNode? FileValue, EntryView? Entry, JsonNode? SavedHere);

    /// <summary>One setting as the page shows it, for any settings object: the server's, a database's or a
    /// set of custom settings, whose layers say what <paramref name="marks"/> holds.</summary>
    object settingView(SettingDefinition definition, Type rootType, object root, string prefix, SettingMarks marks) {
        var path = prefix + definition.Path;
        var description = SettingsAccessor.Describe(rootType, path);
        var value = SettingsAccessor.Read(root, path);
        var (overridden, configured, codeSet, inOverrides, fileValue, entry, savedHere) = marks;
        var isSecret = definition.Secret;
        return new {
            Path = path,
            definition.Label,
            definition.Help,
            definition.Unit,
            definition.Placeholder,
            definition.Picker,
            definition.Generate,
            definition.Link,
            definition.Confirm,
            // the sibling is named relative to the element, so it needs the same prefix to be found
            VisibleWhen = VisibilityView.From(definition.VisibleWhen, prefix),
            HiddenWhen = VisibilityView.From(definition.HiddenWhen, prefix),
            PickerWhen = VisibilityView.From(definition.PickerWhen, prefix),
            Secret = isSecret,
            ReadOnly = definition.ReadOnly || description.Property.SetMethod?.IsPublic != true,
            Applies = definition.Applies.ToString().ToLowerInvariant(),
            Editor = (definition.Editor ?? description.Editor).ToString().ToLowerInvariant(),
            description.Optional,
            Choices = choices(description, definition, value),
            // the choices of a suggested-values setting are a starting point, not the set of legal
            // values, so the field stays a text field with the list beside it; a picker says the
            // same about itself with AllowCustom, for a list that is only known at runtime
            AllowCustom = description.EnumNames == null && (definition.Suggestions != null || definition.AllowCustom),
            // a secret is never handed back to the browser: the field shows whether one is set, and
            // a save only carries it when someone actually typed a new one
            Value = isSecret ? null : value,
            Default = isSecret ? null : description.DefaultValue,
            HasValue = hasValue(value),
            IsDefault = !definition.ReadOnly && sameValue(value, description.DefaultValue),
            Overridden = overridden,
            ConfiguredValue = overridden && !isSecret ? configured : null,
            // set by OnServerSettingsInit and its kind at every start: locked like a configured one
            CodeSet = codeSet,
            // saved in relatude.db.overrides.json rather than coming from relatude.db.json, and what
            // relatude.db.json has instead - the value a reset to the file puts back
            InOverrides = inOverrides,
            FileValue = isSecret ? null : fileValue,
            FileHasValue = hasValue(fileValue),
            Entry = entry,
            SavedHere = isSecret ? null : savedHere,
            // a setting every installation should agree on, saved as this installation's own
            Warning = inOverrides ? definition.InOverridesWarning : null,
        };
    }

    /// <summary>
    /// The choices of an enum setting, minus the members the catalog excludes - a value the settings
    /// file is not allowed to hold. The value the setting currently has is kept regardless, so an
    /// excluded one that is already stored is visible instead of silently reading as unset.
    ///
    /// A free text setting whose catalog entry carries <see cref="SettingDefinition.Suggestions"/>
    /// reports them the same way, together with <c>AllowCustom</c>; nothing is excluded there, since
    /// the list does not bound the value in the first place.
    /// </summary>
    static object[]? choices(SettingsAccessor.PropertyDescription description, SettingDefinition definition, JsonNode? value) {
        if (description.EnumNames == null) {
            if (definition.Suggestions == null) return null;
            return [.. definition.Suggestions.Select(s => (object)new { s.Value, Label = s.Value, s.Hint })];
        }
        var excluded = definition.ExcludedChoices;
        var current = value is JsonValue v && v.TryGetValue<string>(out var name) ? name : null;
        return [.. description.EnumNames
            .Where(n => excluded == null || !excluded.Contains(n, StringComparer.OrdinalIgnoreCase)
                     || string.Equals(n, current, StringComparison.OrdinalIgnoreCase))
            .Select(n => (object)new { Value = n, Label = n })];
    }

    // ---- what points at a collection element, and what that means for removing it ----

    sealed record Usage(string[] UsedBy, string[] Blocking, string? RemoveWarning);

    Usage describeUsage(string listPath, Guid id, Guid? containerId) => listPath switch {
        "IOSettings" => ioProviderUsage(id, containerId),
        "FileStoreSettings" => fileStoreUsage(id, containerId),
        "DatamodelSources" => datamodelSourceUsage(),
        "LocalSettings.ValueIndexes" => indexEngineUsage(id, containerId, "value", local => local.DefaultValueIndex),
        "LocalSettings.TextIndexes" => indexEngineUsage(id, containerId, "text", local => local.DefaultTextIndex),
        "LocalSettings.VectorIndexes" => indexEngineUsage(id, containerId, "vector", local => local.DefaultVectorIndex),
        _ => new Usage([], [], null),
    };

    /// <summary>
    /// An index engine is referred to by one thing: the default of its kind on the same database
    /// (properties cannot name an engine yet). That reference blocks removal, since a default naming
    /// an engine its list lacks stops the database from opening. Removing an engine nothing points at
    /// costs nothing at once - its files stay where they are - so that only gets a warning.
    /// </summary>
    Usage indexEngineUsage(Guid id, Guid? containerId, string kind, Func<SettingsLocal, Guid> defaultOf) {
        var used = new List<string>();
        var local = containerId == null ? null : getContainer(containerId.Value).Settings.LocalSettings;
        if (local != null && defaultOf(local) == id) used.Add("the default " + kind + " index engine");
        var warning = "The engine's folder below the index folder is left on disk; delete it by hand if the engine is not coming back."
            + " An index that lived in it is rebuilt in the engine the default names when the database is next opened.";
        return new Usage([.. used], [.. used], warning);
    }

    /// <summary>
    /// Everything pointing at a storage provider, across every database - not only the one being
    /// edited. Providers are declared per database but <see cref="RelatudeDBServer.TryGetIO"/> resolves
    /// an id across all of them, so a provider another database leans on is one this page must not
    /// remove. Everything that points at a provider breaks without it, so every use blocks.
    /// </summary>
    Usage ioProviderUsage(Guid id, Guid? containerId) {
        var used = new List<string>();
        foreach (var container in _server.GetContainers()) {
            var s = container.Settings;
            // the database being edited is the one the reader is looking at, so naming it in every
            // line would only crowd out the ones that matter: the uses somewhere else
            var of = s.Id == containerId ? "" : " of \"" + (string.IsNullOrEmpty(s.Name) ? s.Id.ToString() : s.Name) + "\"";
            void note(Guid? assigned, string role) {
                if (assigned == id) used.Add(role + of);
            }
            note(s.IoDatabase, "the database files");
            note(s.IoDatabaseSecondary, "the secondary log");
            note(s.IoIndexes, "the index files");
            note(s.IoBackup, "the backups");
            note(s.IoLog, "the activity log");
            foreach (var store in s.FileStoreSettings ?? []) {
                if (store.IoProviderId == id) used.Add("a FileValue provider" + of);
            }
            foreach (var source in s.DatamodelSources ?? []) {
                if (source.FileIO == id) used.Add("the datamodel source \"" + (source.Name ?? source.Id.ToString()) + "\"" + of);
            }
        }
        return new Usage([.. used], [.. used], null);
    }

    /// <summary>
    /// A file store is different: an assignment pointing at it blocks removal, but the real cost is
    /// invisible from here. Every uploaded file records the id of the store it went into, so removing
    /// a store that holds files leaves those file values pointing at nothing. Finding out whether it
    /// holds any means walking every node, which is what the Files section is for - so this warns
    /// rather than blocks.
    /// </summary>
    Usage fileStoreUsage(Guid id, Guid? containerId) {
        var used = new List<string>();
        foreach (var container in _server.GetContainers()) {
            var s = container.Settings;
            if (s.LocalSettings?.DefaultFileStore != id) continue;
            used.Add("the default FileValue provider" + (s.Id == containerId ? "" : " of \"" + (string.IsNullOrEmpty(s.Name) ? s.Id.ToString() : s.Name) + "\""));
        }
        var warning = "Files already uploaded into this FileValue provider record its id and stop resolving once it is gone."
            + " The missing-file scan under Files is what tells you whether it holds any.";
        return new Usage([.. used], [.. used], warning);
    }

    /// <summary>
    /// Nothing in the settings points at a model source, so nothing blocks removing one - but what it
    /// costs is not visible from the settings file either. The types it defines leave the model, and
    /// the nodes already stored under them are read back as bare nodes, since a node whose type the
    /// model no longer has falls back to the base type and loses the properties that type declared.
    /// Turning the source off does exactly the same thing while keeping what it says, so the warning
    /// names that as the way back.
    /// </summary>
    static Usage datamodelSourceUsage() => new([], [],
        "The node types and relations it defines leave the model when the database is next opened, and nodes already"
        + " stored under them are read back without the properties those types declared. Turning it off instead has the"
        + " same effect on the model and keeps the definition here.");

    static IEnumerable<object> elements(object root, string path) {
        var (owner, property) = arrayProperty(root, path, create: false);
        if (owner == null || property.GetValue(owner) is not System.Collections.IEnumerable items) yield break;
        foreach (var item in items) if (item != null) yield return item;
    }

    static Guid idOf(object item) =>
        item.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.Instance)?.GetValue(item) is Guid id ? id : Guid.Empty;

    static object[] cultures() {
        return [.. CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Where(c => !string.IsNullOrEmpty(c.Name))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => (object)new { Value = c.Name, Label = c.Name, Hint = c.EnglishName })];
    }

    static bool hasValue(JsonNode? value) {
        if (value == null) return false;
        if (value is JsonValue v && v.TryGetValue<string>(out var text)) return !string.IsNullOrEmpty(text);
        return true;
    }

    // an unset optional string and an empty one are the same setting to whoever reads the page, so
    // they must not show up as a difference from the default
    static bool sameValue(JsonNode? a, JsonNode? b) {
        if (!hasValue(a) && !hasValue(b)) return true;
        return JsonNode.DeepEquals(a, b);
    }

    // ---- writing ----

    object saveServer(SaveServerSettingsPayload payload) {
        lock (_saveLock) {
            var settings = _server.Settings;
            var result = apply(SettingsCatalog.Server, settings, payload.Values, containerId: null);
            if (result.Changed.Count > 0) _server.UpdateWAFServerSettingsFile();
            var entries = entriesAfterSave(result.Changed, null, payload.ToProject);
            return new { result.Changed, result.Rejected, Reopened = false, Entries = entries, Settings = buildServer() };
        }
    }

    object saveDatabase(SaveDatabaseSettingsPayload payload) {
        lock (_saveLock) {
            var container = getContainer(payload.StoreId);
            var settings = container.Settings;
            var defaultPaths = ModelEditor.DatamodelSourceWriter.DefaultPaths(settings.DatamodelSources);
            var shortNameBefore = DatabaseShortName.Of(settings);
            var result = apply(SettingsCatalog.Database, settings, payload.Values, payload.StoreId);
            // a model source renamed here keeps reading from the folder named after its old name
            ModelEditor.DatamodelSourceWriter.KeepDefaultPaths(defaultPaths, settings.DatamodelSources);
            var reopened = false;
            SavedEntries? entries = null;
            if (result.Changed.Count > 0) {
                forgetChangedIOProviders(result.Changed);
                _server.UpdateWAFServerSettingsFile();
                entries = entriesAfterSave(result.Changed, payload.StoreId, payload.ToProject);
                // the settings object the container already holds is the one that was just edited, so
                // re-applying it is only a close and open - which is what makes open-time settings take
                if (payload.Reopen && container.IsOpenOrOpening()) {
                    container.ApplyNewSettings(settings, reopenIfOpen: true);
                    reopened = true;
                }
                // a closed database's logger is rebuilt on the new short name, which moves its log definitions
                if (!reopened && !string.Equals(DatabaseShortName.Of(settings), shortNameBefore, StringComparison.Ordinal)) container.ForgetStandaloneLogger();
            }
            return new { result.Changed, result.Rejected, Reopened = reopened, Entries = entries, Settings = buildDatabase(payload.StoreId) };
        }
    }

    /// <summary>
    /// Saves database settings by path the way the settings page does, without reopening anything: for a
    /// page that changes a setting as part of what it does (the rewrite dialog, the target store's hash).
    /// The same checks apply - a setting decided by configuration or by code is refused - and what was
    /// refused is returned.
    /// </summary>
    internal List<RejectedSetting> SaveDatabaseValues(Guid storeId, Dictionary<string, JsonElement> values) {
        lock (_saveLock) {
            var settings = getContainer(storeId).Settings;
            var result = apply(SettingsCatalog.Database, settings, values, storeId);
            if (result.Changed.Count > 0) _server.UpdateWAFServerSettingsFile();
            return result.Rejected;
        }
    }

    /// <summary>
    /// Live IO providers are built once and cached by id, so a provider whose folder or container has
    /// just changed would keep serving the old location even after the database is reopened. Dropping
    /// the cached instance is what makes the edit real; anything still holding the old one keeps
    /// working off it until it lets go.
    /// </summary>
    void forgetChangedIOProviders(IEnumerable<string> changedPaths) {
        const string prefix = "IOSettings[";
        foreach (var path in changedPaths) {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var close = path.IndexOf(']');
            if (close > prefix.Length && Guid.TryParse(path[prefix.Length..close], out var id)) _server.ForgetIOProvider(id);
        }
    }

    object listAdd(ListAddPayload payload) {
        var (id, rejected) = AddListItem(payload.StoreId, payload.Path, payload.Values);
        return new { Added = id, Rejected = rejected, Settings = buildDatabase(payload.StoreId) };
    }

    /// <summary>
    /// Adds an element to one of the database's list groups and saves, the way the settings page does:
    /// seeded from the list's <see cref="SettingListDefinition.NewItem"/>, then the values given, each
    /// checked against the list's fields. For a page that edits one list with an editor of its own - the
    /// scheduler. Returns the new element's id and the values that were refused.
    /// </summary>
    internal (Guid Id, List<RejectedSetting> Rejected) AddListItem(Guid storeId, string path, Dictionary<string, JsonElement>? values) {
        lock (_saveLock) {
            var payload = new ListAddPayload(storeId, path, values);
            var settings = getContainer(payload.StoreId).Settings;
            var list = findList(payload.Path);
            requireUnlockedList(list, payload.StoreId);
            var (owner, property) = arrayProperty(settings, list.Path, create: true);
            var elementType = property.PropertyType.GetElementType()!;
            var item = Activator.CreateInstance(elementType) ?? throw new Exception("Could not create a " + list.ItemName + ".");
            elementType.GetProperty("Id")!.SetValue(item, SecureGuid.New());
            append(owner!, property, item);
            var id = idOf(item);
            var prefix = list.Path + "[" + id + "].";
            var rejected = new List<RejectedSetting>();
            foreach (var (field, value) in list.NewItem ?? []) {
                SettingsAccessor.Write(settings, prefix + field, JsonSerializer.SerializeToElement(value));
            }
            foreach (var (field, value) in payload.Values ?? []) {
                var definition = list.Fields.FirstOrDefault(f => string.Equals(f.Path, field, StringComparison.OrdinalIgnoreCase));
                if (definition == null || definition.ReadOnly) {
                    rejected.Add(new RejectedSetting(field, "Not a field of a " + list.ItemName + "."));
                    continue;
                }
                try {
                    SettingsAccessor.Write(settings, prefix + field, value);
                } catch (Exception error) {
                    rejected.Add(new RejectedSetting(field, error.Message));
                }
            }
            // a new element that has to name a storage provider starts on the one holding the database,
            // so it is usable as added rather than pointing at nothing. Only a field that cannot be left
            // empty: an optional one - a model source's file provider - means something by being unset,
            // and filling it in would pick a behaviour nobody asked for
            foreach (var field in list.Fields.Where(f => f.Picker == "ioProviders")) {
                if (SettingsAccessor.Describe(elementType, field.Path).Optional) continue;
                var current = SettingsAccessor.Read(settings, prefix + field.Path)?.GetValue<string>();
                if (!string.IsNullOrEmpty(current) && current != Guid.Empty.ToString()) continue;
                if (settings.IoDatabase is Guid database && database != Guid.Empty) {
                    SettingsAccessor.Write(settings, prefix + field.Path, JsonSerializer.SerializeToElement(database.ToString()));
                }
            }
            _server.UpdateWAFServerSettingsFile();
            return (id, rejected);
        }
    }

    object listRemove(ListItemPayload payload) {
        RemoveListItem(payload.StoreId, payload.Path, payload.Id);
        return new { Removed = payload.Id, Settings = buildDatabase(payload.StoreId) };
    }

    /// <summary>Removes an element of one of the database's list groups and saves, with the checks the
    /// settings page makes. See <see cref="AddListItem"/>.</summary>
    internal void RemoveListItem(Guid storeId, string path, Guid id) {
        lock (_saveLock) {
            var payload = new ListItemPayload(storeId, path, id);
            var settings = getContainer(payload.StoreId).Settings;
            var list = findList(payload.Path);
            requireUnlockedList(list, payload.StoreId);
            var blocking = describeUsage(list.Path, payload.Id, payload.StoreId).Blocking;
            if (blocking.Length > 0) {
                throw new Exception("This " + list.ItemName + " is still used as " + string.Join(", ", blocking)
                    + ". Point those somewhere else first. ");
            }
            var (owner, property) = arrayProperty(settings, list.Path, create: false);
            var before = owner == null ? [] : existing(owner, property);
            var after = before.Where(item => idOf(item) != payload.Id).ToArray();
            if (after.Length == before.Length) throw new Exception("That " + list.ItemName + " is already gone. ");
            // the last element gone from a list relatude.db.json does not have at all: back to no list,
            // which is what that file says, rather than an empty one the overrides file would have to keep
            var file = _server.OverridesFile;
            var none = after.Length == 0 && file != null && file.FileValue(SettingsOverlay.OverridePath(payload.StoreId, list.Path)) == null;
            property.SetValue(owner, none ? null : toArray(property.PropertyType.GetElementType()!, after));
            if (string.Equals(list.Path, "IOSettings", StringComparison.OrdinalIgnoreCase)) _server.ForgetIOProvider(payload.Id);
            _server.UpdateWAFServerSettingsFile();
        }
    }

    /// <summary>
    /// The object holding a list and the array property on it. A list path may reach into a nested
    /// settings object ("LocalSettings.ValueIndexes"); with <paramref name="create"/> the objects on
    /// the way are made when missing - adding the first engine to a database whose LocalSettings is
    /// null - and without it a missing one comes back as a null owner, meaning an empty list.
    /// </summary>
    static (object? Owner, PropertyInfo Property) arrayProperty(object root, string path, bool create) {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
        var segments = path.Split('.');
        object? owner = root;
        var type = root.GetType();
        for (var i = 0; i < segments.Length - 1; i++) {
            var step = type.GetProperty(segments[i], flags) ?? throw new Exception("\"" + path + "\" is not an editable list.");
            var next = owner == null ? null : step.GetValue(owner);
            if (next == null && create && owner != null) {
                next = Activator.CreateInstance(step.PropertyType) ?? throw new Exception("Could not create " + step.Name + ".");
                step.SetValue(owner, next);
            }
            owner = next;
            type = step.PropertyType;
        }
        var property = type.GetProperty(segments[^1], flags);
        if (property?.PropertyType.IsArray != true) throw new Exception("\"" + path + "\" is not an editable list.");
        return (owner, property);
    }
    static object[] existing(object owner, PropertyInfo property) =>
        ((System.Collections.IEnumerable?)property.GetValue(owner))?.Cast<object>().ToArray() ?? [];
    static Array toArray(Type elementType, object[] items) {
        var array = Array.CreateInstance(elementType, items.Length);
        for (var i = 0; i < items.Length; i++) array.SetValue(items[i], i);
        return array;
    }
    static void append(object owner, PropertyInfo property, object item) {
        property.SetValue(owner, toArray(property.PropertyType.GetElementType()!, [.. existing(owner, property), item]));
    }

    static SettingListDefinition findList(string path) {
        var list = SettingsCatalog.Database.SelectMany(s => s.Groups).Select(g => g.List)
            .FirstOrDefault(l => l != null && string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase));
        return list ?? throw new Exception("\"" + path + "\" is not an editable list. ");
    }

    void requireUnlockedList(SettingListDefinition list, Guid containerId) {
        var decidedBy = _server.DecidedOutsideTheSettingsFiles(SettingsOverlay.OverridePath(containerId, list.Path));
        if (decidedBy != null) {
            throw new Exception("The " + list.ItemName + " list is set by " + decidedBy + " and cannot be changed here. ");
        }
    }

    sealed record ApplyResult(List<string> Changed, List<RejectedSetting> Rejected);

    ApplyResult apply(SettingSectionDefinition[] catalog, object root, Dictionary<string, JsonElement>? values, Guid? containerId) {
        var changed = new List<string>();
        var rejected = new List<RejectedSetting>();
        if (values == null || values.Count == 0) return new ApplyResult(changed, rejected);
        var groups = catalog.SelectMany(s => s.Groups).ToArray();
        var byPath = groups.SelectMany(g => g.Settings).ToDictionary(s => s.Path, StringComparer.OrdinalIgnoreCase);
        var lists = groups.Select(g => g.List).OfType<SettingListDefinition>().ToArray();
        foreach (var (path, value) in values) {
            var definition = byPath.GetValueOrDefault(path) ?? listField(lists, path);
            if (definition == null) {
                rejected.Add(new RejectedSetting(path, "Not an editable setting."));
                continue;
            }
            if (definition.ReadOnly) {
                rejected.Add(new RejectedSetting(path, definition.Label + " cannot be changed here."));
                continue;
            }
            // writing an overridden setting would be silently undone: the value on disk is restored
            // before saving, and configuration - or the application's code - is applied over it again
            // at the next start
            var decidedBy = _server.DecidedOutsideTheSettingsFiles(SettingsOverlay.OverridePath(containerId, path));
            if (decidedBy != null) {
                rejected.Add(new RejectedSetting(path, definition.Label + " is set by " + decidedBy + " and cannot be changed here."));
                continue;
            }
            var problem = valueProblem(path, value, containerId);
            if (problem != null) {
                rejected.Add(new RejectedSetting(path, problem));
                continue;
            }
            try {
                if (SettingsAccessor.Write(root, path, value)) changed.Add(path);
            } catch (Exception error) {
                rejected.Add(new RejectedSetting(path, error.Message));
            }
        }
        return new ApplyResult(changed, rejected);
    }

    /// <summary>What is wrong with a value that its type alone does not catch, or null. A database's
    /// short name names a folder, and two databases with one would share it.</summary>
    string? valueProblem(string path, JsonElement value, Guid? containerId) {
        if (containerId is not Guid storeId || !string.Equals(path, nameof(NodeStoreContainerSettingsBase.ShortName), StringComparison.OrdinalIgnoreCase)) return null;
        var shortName = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var problem = DatabaseShortName.Problem(shortName);
        if (problem != null) return problem;
        var wanted = string.IsNullOrWhiteSpace(shortName) ? null : shortName.Trim();
        var other = _server.GetContainers().FirstOrDefault(c => c.Settings.Id != storeId && DatabaseShortName.Same(DatabaseShortName.Of(c.Settings), wanted));
        if (other == null) return null;
        var otherName = string.IsNullOrEmpty(other.Settings.Name) ? other.Settings.Id.ToString() : other.Settings.Name;
        return wanted == null
            ? "The database \"" + otherName + "\" has no short name, and only one database can be without one: its settings are kept directly in " + Defaults.SettingsFolderPath + ". Give this one a short name."
            : "The database \"" + otherName + "\" already has the short name \"" + wanted + "\". Each database needs its own: it names the folder its settings files are kept in.";
    }

    /// <summary>Matches "IOSettings[8f1c...].Path" back to the field it came from, so an element's
    /// fields are validated against the catalog exactly like a top level setting.</summary>
    static SettingDefinition? listField(SettingListDefinition[] lists, string path) {
        var open = path.IndexOf('[');
        var close = path.IndexOf("].", StringComparison.Ordinal);
        if (open <= 0 || close < open) return null;
        var listPath = path[..open];
        var field = path[(close + 2)..];
        var list = lists.FirstOrDefault(l => string.Equals(l.Path, listPath, StringComparison.OrdinalIgnoreCase));
        return list?.Fields.FirstOrDefault(f => string.Equals(f.Path, field, StringComparison.OrdinalIgnoreCase));
    }

    NodeStoreContainer getContainer(Guid storeId) {
        if (!_server.Containers.TryGetValue(storeId, out var container)) throw new Exception("Database not found. ");
        return container;
    }
}

sealed record RejectedSetting(string Path, string Reason);
/// <summary>A field's visibility rule as the page sees it: the sibling named relative to the element, so it needs the same prefix to be found; the And-ed condition likewise.</summary>
sealed record VisibilityView(string Path, string[] Values, VisibilityView? And) {
    public static VisibilityView? From(Settings.SettingVisibility? rule, string prefix)
        => rule == null ? null : new(prefix + rule.Path, rule.Values, From(rule.And, prefix));
}
sealed record AiModelsPayload(string? TypeName, string? ServiceUrl);
sealed record DatabaseSettingsPayload(Guid StoreId);
/// <summary>ToProject: what was saved is then moved into the project's file, but for what stays on the installation.</summary>
sealed record SaveServerSettingsPayload(Dictionary<string, JsonElement>? Values, bool ToProject = false);
sealed record SaveDatabaseSettingsPayload(Guid StoreId, Dictionary<string, JsonElement>? Values, bool Reopen, bool ToProject = false);
sealed record ListAddPayload(Guid StoreId, string Path, Dictionary<string, JsonElement>? Values);
sealed record ListItemPayload(Guid StoreId, string Path, Guid Id);
