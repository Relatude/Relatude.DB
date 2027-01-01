using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Relatude.DB.AI;
using Relatude.DB.CodeGeneration;
using Relatude.DB.Datamodels;
using Relatude.DB.IO;
using Relatude.DB.NodeServer.Icons;
using Relatude.DB.NodeServer.ModelEditor;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The data model editor of one database. The model travels as the JSON <see cref="DatamodelJson"/>
/// writes (a JsonElement inside the responses, so its property names are the model's own rather than
/// camelCased): the client edits that object and posts it back whole as the draft, and the server
/// never has to know which field changed. Drafts and history live in the database's primary storage
/// provider (<see cref="DatamodelDrafts"/>); validation and activation are
/// <see cref="DatamodelValidator"/> and <see cref="DatamodelActivator"/>.
/// </summary>
sealed partial class UIDatamodel {
    readonly RelatudeDBServer _server;
    static readonly QueryContext countContext = QueryContext.AllContent;
    internal UIDatamodel(RelatudeDBServer server) => _server = server;

    internal void Register(UICommands commands) {
        commands.Register("datamodel.read", ctx => get(ctx.Payload<StorePayload>().StoreId), compress: true);
        commands.Register("datamodel.typeCounts", ctx => typeCountsOnly(ctx.Payload<StorePayload>().StoreId));
        commands.Register("datamodel.schema", ctx => DatamodelCatalog.Schema);
        commands.Register("datamodel.draftSave", ctx => saveDraft(ctx.Payload<DraftPayload>()));
        commands.Register("datamodel.draftDiscard", ctx => discardDraft(ctx.Payload<StorePayload>().StoreId));
        commands.Register("datamodel.validate", ctx => validate(ctx.Payload<ValidatePayload>()));
        commands.Register("datamodel.rulesCheck", ctx => rulesCheck(ctx.Payload<RulesPayload>()));
        commands.Register("datamodel.activate", ctx => activate(ctx.Payload<ActivatePayload>()));
        commands.Register("datamodel.historyLoad", ctx => historyLoad(ctx.Payload<HistoryPayload>()), compress: true);
        commands.Register("datamodel.historyDelete", ctx => historyDelete(ctx.Payload<HistoryPayload>()));
        commands.Register("datamodel.export", ctx => export(ctx.Payload<ExportPayload>()));
        commands.Register("datamodel.code", ctx => code(ctx.Payload<CodePayload>()));
        // the overrides in DATA, and moving them into SETTINGS
        commands.Register("datamodel.overrides", ctx => overridesGet(ctx.Payload<StorePayload>().StoreId));
        commands.Register("datamodel.overridesMove", ctx => overridesMove(ctx.Payload<OverridesPathsPayload>()));
        commands.Register("datamodel.overridesSettingsText", ctx => overridesSettingsText(ctx.Payload<OverridesPathsPayload>()));
        // the type reference form: process wide lookups, on demand (see AssemblyScanner)
        commands.Register("datamodel.scanAssemblies", ctx => AssemblyScanner.ScanAssemblies());
        commands.Register("datamodel.scanNamespaces", ctx => AssemblyScanner.ScanNamespaces(ctx.Payload<ReferencePayload>().Reference));
        commands.Register("datamodel.probeTypes", ctx => { var p = ctx.Payload<ProbePayload>(); return AssemblyScanner.Probe(p.Reference, p.Namespace); });
        commands.Register("datamodel.iconsAi", async ctx => await iconsAi(ctx.Cancellation));
        commands.Register("datamodel.iconsSuggest", async ctx => await iconsSuggest(ctx.Payload<IconsSuggestPayload>(), ctx.Cancellation));
    }

    NodeStoreContainer container(Guid storeId) {
        if (!_server.Containers.TryGetValue(storeId, out var c)) throw new Exception("Database not found. ");
        return c;
    }
    DatamodelDrafts drafts(NodeStoreContainer c) {
        var io = _server.GetOrNullIO(c.Settings.IoDatabase);
        if (io == null) throw new Exception("The database has no primary storage provider (IoDatabase), so there is nowhere to keep a draft. ");
        return new DatamodelDrafts(io);
    }

    // ---- the page ----

    // The active model as the page shows it, built again only when the store opens with another one:
    // every open makes a new DatamodelAsLoadedJson string, so its identity is the version. Shared read
    // only, like the live store's own model.
    sealed record ActiveModel(string? LoadedJson, Datamodel Model, Guid Checksum, JsonElement Element);
    readonly ConcurrentDictionary<Guid, ActiveModel> _active = new();
    ActiveModel activeModel(NodeStoreContainer c) {
        var json = c.DatamodelAsLoadedJson;
        if (json != null && _active.TryGetValue(c.Settings.Id, out var cached) && ReferenceEquals(cached.LoadedJson, json)) return cached;
        var model = json != null ? DatamodelValidator.FromLoadedJson(json) : new DatamodelValidator(_server, c).LoadActive();
        var built = new ActiveModel(json, model, DatamodelJson.Checksum(model), element(model));
        if (json != null) _active[c.Settings.Id] = built;
        return built;
    }

    object get(Guid storeId) {
        var c = container(storeId);
        var state = c.StateName;
        ActiveModel? active = null;
        string? activeError = null;
        try {
            active = activeModel(c);
        } catch (Exception error) {
            activeError = error.Message;
        }
        DatamodelDrafts? store = null;
        string? draftError = null;
        try { store = drafts(c); } catch (Exception error) { draftError = error.Message; }
        DatamodelDraft? draft = null;
        List<DatamodelHistoryEntry> history = [];
        if (store != null) {
            try {
                draft = store.LoadDraft();
                // a draft written into compiled source code is finished once the sources load as the draft:
                // the application has been rebuilt with it. Normally noticed when the store opens; checked
                // here too for a database that was closed when the application restarted
                if (draft != null && active != null && store.RemoveIfActivated(draft, active.Model)) draft = null;
            } catch (Exception error) {
                draftError = "The draft could not be read: " + error.Message;
            }
            try { history = store.ListHistory(); } catch { }
        }
        var overlay = _server.ConfigurationOverlay;
        var sourcesLocked = overlay != null && overlay.IsOverridden(Settings.SettingsOverlay.OverridePath(c.Settings.Id, "DatamodelSources"), out _);
        return new {
            StoreId = storeId,
            Open = c.IsOpen(),
            State = state,
            RootFolder = _server.RootDataFolderPath,
            BaseTypeId = NodeConstants.BaseNodeTypeId,
            CodeSourceId = DatamodelSource.CodeSourceId,
            Active = active == null ? null : new { active.Checksum, Model = active.Element },
            ActiveError = activeError,
            Draft = draft == null ? null : describeDraft(draft, withModel: true),
            DraftError = draftError,
            History = history.Select(describeHistory),
            TypeCounts = typeCounts(c, active?.Model, out var countsComplete),
            // false when a transaction held the store: the counts left out are not known yet, and the page
            // asks for them again (datamodel.typeCounts) instead of showing them as nothing
            TypeCountsComplete = countsComplete,
            Sources = describeSources(c, active?.Model),
            SourcesLocked = sourcesLocked,
            IoProviders = (c.Settings.IOSettings ?? []).Select(io => new { io.Id, io.Name }),
            // where the overrides are kept; what is in force rides in the model (Datamodel.Overrides)
            Overrides = describeOverridesFiles(c),
        };
    }
    /// <summary>
    /// The two files a database's overrides are kept in. The model carries what is in force - the SETTINGS
    /// file's with the DATA file's merged over them - so the SETTINGS file's own content comes along too: the
    /// page tells from it which of the two an override is in, and what taking one away goes back to.
    /// </summary>
    object describeOverridesFiles(NodeStoreContainer c) {
        var file = c.OverridesFile;
        JsonElement? settings = null;
        string? settingsError = null;
        try {
            var o = file.ReadSettings();
            if (o != null) settings = JsonSerializer.SerializeToElement(o, DatamodelJson.Options);
        } catch (Exception error) {
            settingsError = error.Message;
        }
        // what the page's Changed here button says: the entries the DATA file holds
        int dataCount = 0;
        string? dataError = null;
        try {
            if (file.CanWrite) dataCount = DatamodelOverridesLayers.Entries(file.ReadDataLayer(_server)).Count();
        } catch (Exception error) {
            dataError = error.Message;
        }
        return new {
            PlanId = DatamodelOverridesFile.PlanId,
            file.DataLocation,
            Writable = file.CanWrite,
            Exists = safe(() => file.Exists(_server)),
            DataCount = dataCount,
            DataError = dataError,
            file.SettingsLocation,
            SettingsExists = safe(() => file.SettingsExists),
            Settings = settings,
            SettingsError = settingsError,
            // where Relatude.Settings is not the one in source control, moving overrides into it is undone by the next deployment
            Development = _server.IsDevelopment,
            Environment = _server.EnvironmentName,
            SettingsHasComments = safe(() => file.SettingsHasComments),
        };
    }
    static bool safe(Func<bool> f) { try { return f(); } catch { return false; } }
    static JsonElement element(Datamodel model) {
        using var document = JsonDocument.Parse(DatamodelJson.Serialize(model));
        return document.RootElement.Clone();
    }
    static object describeDraft(DatamodelDraft draft, bool withModel) => new {
        draft.SavedUtc,
        draft.Checksum,
        draft.BaseChecksum,
        draft.AwaitingRebuild,
        draft.AwaitingRebuildSinceUtc,
        draft.FilesWritten,
        draft.FilesDeleted,
        draft.Note,
        Model = withModel ? element(draft.Model) : (JsonElement?)null,
    };
    static object describeHistory(DatamodelHistoryEntry e) => new { e.Key, e.SavedUtc, e.Reason, e.Checksum, e.NodeTypes, e.Relations, e.Properties, e.Size };
    static Dictionary<Guid, long> typeCounts(NodeStoreContainer c, Datamodel? active, out bool complete) {
        complete = true;
        if (active == null || !c.IsOpen() || c.Store == null) return [];
        return UITypeCounts.Count(c.Store, active.NodeTypes.Values.Where(t => !t.IsInnerNode).Select(t => t.Id), countContext, out complete);
    }
    /// <summary>The type counts alone, for a page that loaded while a transaction kept some of them from it.</summary>
    object typeCountsOnly(Guid storeId) {
        var c = container(storeId);
        if (!c.IsOpen() || c.Store == null) return new { TypeCounts = new Dictionary<Guid, long>(), TypeCountsComplete = true };
        var counts = typeCounts(c, c.Store.Datastore.Datamodel, out var complete);
        return new { TypeCounts = counts, TypeCountsComplete = complete };
    }
    object[] describeSources(NodeStoreContainer c, Datamodel? active) {
        var root = _server.RootDataFolderPath;
        var settings = (c.Settings.DatamodelSources ?? []).ToList();
        var all = settings.Select(s => (source: s, inSettings: true)).ToList();
        if (active != null) {
            foreach (var s in active.Sources) if (!settings.Any(x => x.Id == s.Id)) all.Add((s, false));
        }
        return all.Select(x => {
            var s = x.source;
            var (writable, reason, rebuild) = DatamodelSourceWriter.Writability(s, root);
            string? resolved = null;
            bool? exists = null;
            try {
                if (s.Type == DatamodelSourceType.CompiledTypes) {
                    resolved = DatamodelSourceLoader.ResolveSourceCodeFolder(s, root);
                    if (resolved != null) exists = Directory.Exists(resolved);
                } else if (s.IsJsonFiles && s.FileIO != null) {
                    resolved = "provider " + s.FileIO + " / " + s.Reference;
                } else if (s.Type == DatamodelSourceType.RuntimeTypes) {
                    resolved = DatamodelSourceLoader.ResolveFilePath(s, root);
                    exists = File.Exists(resolved) || Directory.Exists(resolved);
                }
            } catch { }
            var types = active?.NodeTypes.Values.Where(t => t.DatamodelSourceId == s.Id && t.Id != NodeConstants.BaseNodeTypeId).ToList() ?? [];
            var relations = active?.Relations.Values.Where(r => r.DatamodelSourceId == s.Id).ToList() ?? [];
            return (object)new {
                s.Id,
                Name = string.IsNullOrEmpty(s.Name) ? (s.Type == DatamodelSourceType.Code ? "Code" : s.Id.ToString()) : s.Name,
                Type = s.Type.ToString(),
                s.Enabled,
                s.Namespace,
                s.Filepath,
                s.Reference,
                s.FileIO,
                s.SourceCodePath,
                s.GenerateModelFile,
                s.Color,
                IsCode = s.Type == DatamodelSourceType.Code,
                InSettings = x.inSettings,
                Writable = writable,
                ReadOnlyReason = reason,
                RequiresRebuild = rebuild,
                ResolvedPath = resolved,
                PathExists = exists,
                TypeCount = types.Count,
                RelationCount = relations.Count,
                Files = types.Select(t => t.DatamodelSourceFilename).Concat(relations.Select(r => r.DatamodelSourceFilename))
                    .Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase),
            };
        }).ToArray();
    }

    // ---- the draft ----

    object saveDraft(DraftPayload p) {
        var c = container(p.StoreId);
        var store = drafts(c);
        var json = p.Model.GetRawText();
        var model = DatamodelJson.Deserialize(json); // throws on malformed input before anything is written
        var checksum = DatamodelDrafts.ChecksumOf(model);
        var existing = store.PeekDraft();
        Guid? baseChecksum = existing?.BaseChecksum;
        if (baseChecksum == null) {
            try { baseChecksum = activeModel(c).Checksum; } catch { }
        }
        var draft = new DatamodelDraft {
            Model = model,
            Checksum = checksum,
            BaseChecksum = baseChecksum,
            AwaitingRebuild = false, // an edit after a write means the written model is no longer the draft
            Note = p.Note ?? existing?.Note,
        };
        store.SaveDraft(draft);
        return describeDraft(draft, withModel: false);
    }
    object discardDraft(Guid storeId) {
        var c = container(storeId);
        drafts(c).DeleteDraft();
        return new { Ok = true };
    }

    // ---- checking and activating ----

    object validate(ValidatePayload p) {
        var c = container(p.StoreId);
        var validation = new DatamodelValidator(_server, c).Validate(p.Model.GetRawText(), dryRun: p.DryRun);
        return describeValidation(validation);
    }
    object activate(ActivatePayload p) {
        var c = container(p.StoreId);
        var result = new DatamodelActivator(_server, c, drafts(c)).Activate(p.Model.GetRawText(), p.AcceptWarnings, p.Note);
        return new {
            Validation = describeValidation(result.Validation),
            result.NeedsConfirmation,
            result.Activated,
            result.AwaitingRebuild,
            result.Reopened,
            result.SettingsChanged,
            result.FilesWritten,
            result.FilesDeleted,
            result.ChecksumMatches,
            result.OverridesChanged,
            result.TextCleared,
            result.TextReindexQueued,
            result.Message,
        };
    }
    static object describeValidation(DatamodelValidation v) => new {
        Issues = v.Issues.Select(i => new { Severity = i.Severity.ToString().ToLower(), i.Code, i.Message, i.NodeTypeId, i.PropertyId, i.RelationId, i.SourceId, i.File }),
        v.HasErrors,
        v.HasWarnings,
        v.Compiled,
        v.RequiresRebuild,
        v.DraftChecksum,
        v.ActiveChecksum,
        v.TextReindexTypes,
        v.TextIndexOffTypes,
        Plan = v.Plan == null ? null : new {
            v.Plan.SettingsChange,
            v.Plan.OverridesChange,
            v.Plan.RequiresRebuild,
            Sources = v.Plan.Sources.Select(s => new {
                s.SourceId, s.Name, Type = s.Type.ToString(), s.Writable, s.ReadOnlyReason, s.RequiresRebuild, s.Removed, s.Added,
                s.AddedTypes, s.ChangedTypes, s.RemovedTypes, s.AddedRelations, s.ChangedRelations, s.RemovedRelations, s.HasModelChanges,
            }),
            Files = v.Plan.Files.Select(f => new {
                f.SourceId, f.Path, f.RelativePath, Action = f.Action.ToString().ToLower(), f.Exists, f.Changed, f.HandWritten, f.NodeTypeIds, f.RelationIds, f.Content,
            }),
        },
    };

    // ---- history ----

    object historyLoad(HistoryPayload p) {
        var c = container(p.StoreId);
        var entry = drafts(c).LoadHistory(p.Key) ?? throw new Exception("The history entry was not found. ");
        return new { entry.Key, entry.SavedUtc, entry.Reason, entry.Checksum, entry.NodeTypes, entry.Relations, entry.Properties, Model = element(entry.Model!) };
    }
    object historyDelete(HistoryPayload p) {
        var c = container(p.StoreId);
        return new { Deleted = drafts(c).DeleteHistory(p.Key) };
    }

    // ---- the overrides in DATA, and moving them into SETTINGS ----

    /// <summary>
    /// What the DATA file holds, entry by entry, beside what the SETTINGS file says for each: the list the
    /// page moves from. It is the file as the last activation wrote it - a change the draft makes is not in
    /// it yet.
    /// </summary>
    object overridesGet(Guid storeId) {
        var c = container(storeId);
        var file = c.OverridesFile;
        var settings = file.ReadSettingsLayer();
        var data = file.ReadDataLayer(_server);
        return new {
            Files = describeOverridesFiles(c),
            Entries = DatamodelOverridesLayers.Entries(data).Select(e => {
                var settingsValue = DatamodelOverridesLayers.Get(settings, e.Path, out var inSettings);
                return new {
                    e.TypeId,
                    e.PropertyId,
                    e.Attribute,
                    e.TypeName,
                    e.PropertyName,
                    e.OfRelation, // typeId and typeName are then a relation's
                    // null: the SETTINGS value is taken away on this installation, and the source's applies
                    Reset = e.Value == null,
                    Value = e.Value?.DeepClone(),
                    InSettings = inSettings,
                    SettingsValue = settingsValue?.DeepClone(),
                    // says what the SETTINGS file says: comes from there anyway, and goes at the next activation
                    SameAsSettings = inSettings ? JsonNode.DeepEquals(settingsValue, e.Value) : e.Value == null,
                };
            }).ToArray(),
        };
    }
    object overridesMove(OverridesPathsPayload p) {
        var c = container(p.StoreId);
        int moved;
        lock (c.OverridesWriteLock) {
            moved = c.OverridesFile.MoveToSettings(_server, paths(p), activeOrNull(c));
        }
        return new { Moved = moved, View = overridesGet(p.StoreId) };
    }
    object overridesSettingsText(OverridesPathsPayload p) {
        var c = container(p.StoreId);
        var file = c.OverridesFile;
        return new { Content = file.SettingsTextWith(_server, paths(p), activeOrNull(c)), FileName = Settings.DatabaseShortName.DatamodelFileName, file.SettingsLocation };
    }
    static IEnumerable<DatamodelOverridesLayers.AttributePath> paths(OverridesPathsPayload p)
        => (p.Entries ?? []).Where(e => !string.IsNullOrEmpty(e.Attribute)).Select(e => new DatamodelOverridesLayers.AttributePath(e.TypeId, e.PropertyId, e.Attribute, e.OfRelation));
    // only for the names beside the ids
    Datamodel? activeOrNull(NodeStoreContainer c) {
        try { return new DatamodelValidator(_server, c).LoadActive(); } catch { return null; }
    }

    // ---- export ----

    object export(ExportPayload p) {
        var c = container(p.StoreId);
        Datamodel model;
        if (p.Model != null) {
            model = DatamodelJson.Deserialize(p.Model.Value.GetRawText());
        } else {
            model = new DatamodelValidator(_server, c).LoadActive();
        }
        var name = string.IsNullOrEmpty(c.Settings.Name) ? "datamodel" : c.Settings.Name.Replace(' ', '-').ToLowerInvariant();
        if (string.Equals(p.Format, "csharp", StringComparison.OrdinalIgnoreCase)) {
            model.EnsureInitalization();
            var code = ModelGen.GenerateCSharpModelCode(model, p.Attributes ?? true);
            return new { Content = code, FileName = name + ".cs", ContentType = "text/plain" };
        }
        return new { Content = DatamodelJson.Serialize(model), FileName = name + ".json", ContentType = "application/json" };
    }

    // ---- one part of the model as code ----

    /// <summary>
    /// The "As code" tab of the editor's forms: the model, one source, one node type, one property or
    /// one relation, generated as model code to copy into a code editor. The model comes with the call
    /// (the draft being edited), so what the tab shows is what the form says rather than what the
    /// database opened with; without one it is the active model.
    /// </summary>
    object code(CodePayload p) {
        var language = string.IsNullOrEmpty(p.Language) ? "csharp" : p.Language;
        if (!string.Equals(language, "csharp", StringComparison.OrdinalIgnoreCase)) throw new Exception("\"" + language + "\" is not a language the model can be generated in. ");
        var c = container(p.StoreId);
        var model = p.Model != null ? DatamodelJson.Deserialize(p.Model.Value.GetRawText()) : new DatamodelValidator(_server, c).LoadActive();
        model.EnsureInitalization();
        var attributes = p.Attributes ?? true;
        var content = (p.Scope ?? "model").ToLowerInvariant() switch {
            "source" => ModelGen.GenerateCSharpModelCode(model, attributes, t => t.DatamodelSourceId == p.Id, r => r.DatamodelSourceId == p.Id),
            "type" => ModelGen.GenerateCSharpModelCode(model, attributes, t => t.Id == p.Id, _ => false),
            "relation" => ModelGen.GenerateCSharpModelCode(model, attributes, _ => false, r => r.Id == p.Id),
            "property" => propertyCode(model, p, attributes),
            _ => ModelGen.GenerateCSharpModelCode(model, attributes),
        };
        return new { Language = "csharp", Content = content.Trim('\r', '\n') };
    }
    static string propertyCode(Datamodel model, CodePayload p, bool attributes) {
        if (!model.NodeTypes.TryGetValue(p.TypeId ?? Guid.Empty, out var type)) throw new Exception("The node type of the property is not in the model. ");
        if (!type.Properties.TryGetValue(p.Id, out var property)) throw new Exception("The type " + type.CodeName + " has no property " + p.Id + ". ");
        return ModelGen.GenerateCSharpPropertyCode(model, property, attributes);
    }

    async Task<object?> iconsAi(CancellationToken cancellation) {
        var refusal = await UILicense.AccountRefusalAsync(_server, UILicense.AiCompletionAccountKey, "AI service", cancellation);
        return new { Available = refusal == null, Reason = refusal, IconSuggester.TypesPerCall, IconSuggester.MaxTypes };
    }

    async Task<object?> iconsSuggest(IconsSuggestPayload p, CancellationToken cancellation) {
        var c = container(p.StoreId);
        if (await UILicense.AccountRefusalAsync(_server, UILicense.AiCompletionAccountKey, "AI service", cancellation) is { } refusal) throw new Exception(refusal);
        var own = c.Settings.AISettings is { } ai && RelatudeServicesAIProvider.IsProviderName(ai.TypeName) ? ai : null;
        var url = string.IsNullOrWhiteSpace(own?.ServiceUrl) ? UILicense.ConfiguredAiServiceUrl(_server) : own.ServiceUrl;
        var model = string.IsNullOrWhiteSpace(own?.CompletionModel) ? null : own.CompletionModel;
        using var provider = new RelatudeServicesAIProvider(new AIProviderSettings { ServiceUrl = url }, () => _server.Settings.ApiKey);
        return await IconSuggester.SuggestAsync(p.Set ?? "", p.Types ?? [], (prompt, maxTokens) => provider.CompleteAsync(prompt, model, maxTokens), cancellation);
    }

    sealed record StorePayload(Guid StoreId);
    sealed record IconsSuggestPayload(Guid StoreId, string? Set, IconSuggestionType[]? Types);
    sealed record DraftPayload(Guid StoreId, JsonElement Model, string? Note);
    sealed record ValidatePayload(Guid StoreId, JsonElement Model, bool DryRun = true);
    sealed record ActivatePayload(Guid StoreId, JsonElement Model, bool AcceptWarnings, string? Note);
    sealed record HistoryPayload(Guid StoreId, string Key);
    sealed record ExportPayload(Guid StoreId, JsonElement? Model, string Format, bool? Attributes);
    sealed record CodePayload(Guid StoreId, JsonElement? Model, string? Scope, Guid Id, Guid? TypeId, string? Language, bool? Attributes);
    sealed record ReferencePayload(string? Reference);
    sealed record ProbePayload(string? Reference, string? Namespace);
    sealed record OverridesPathsPayload(Guid StoreId, OverridesPath[]? Entries);
    sealed record OverridesPath(Guid TypeId, Guid? PropertyId, string Attribute, bool OfRelation = false);
}
