using System.Text.Json;
using Relatude.DB.CodeGeneration;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.IO;

namespace Relatude.DB.NodeServer.ModelEditor;

/// <summary>
/// Checks a draft model before it is activated, in three layers. First the structure, with every
/// finding reported at once rather than the first one the model's own initialization throws at;
/// then what writing it would do to the sources (<see cref="DatamodelSourceWriter.Plan"/>) and to
/// the stored data; and finally, on request, a dry run: the planned files are written to a scratch
/// folder, loaded the way the database loads its sources, and the mapper code the store would
/// generate from the result is compiled. A model that passes the dry run is one the database will
/// open with. The dry run also compares what comes back from the written files against the draft,
/// so a setting the code generator cannot express is reported before anything is written.
/// </summary>
public sealed class DatamodelValidator {
    readonly RelatudeDBServer _server;
    readonly NodeStoreContainer _container;
    static readonly QueryContext countContext = QueryContext.AllContent;
    public DatamodelValidator(RelatudeDBServer server, NodeStoreContainer container) {
        _server = server;
        _container = container;
    }

    /// <summary>The model the draft is compared against: what the configured sources say right now.
    /// The open database's model when there is one, else the sources loaded afresh.</summary>
    public Datamodel LoadActive() {
        var json = _container.DatamodelAsLoadedJson;
        if (json != null) return FromLoadedJson(json);
        var dm = _container.LoadDatamodelFromSettings();
        dm.EnsureInitalization();
        return dm;
    }
    /// <summary>The model a store opened with, from <see cref="NodeStoreContainer.DatamodelAsLoadedJson"/>, initialized.</summary>
    internal static Datamodel FromLoadedJson(string json) {
        var dm = DatamodelJson.Deserialize(json);
        dm.EnsureInitalization();
        return dm;
    }
    // the active model before it is initialized, which is when overrides can still be applied to it
    string activeJson() => _container.DatamodelAsLoadedJson ?? DatamodelJson.Serialize(_container.LoadDatamodelFromSettings());

    public DatamodelValidation Validate(string draftJson, bool dryRun) {
        var result = new DatamodelValidation();
        Datamodel raw;
        try {
            raw = DatamodelJson.Deserialize(draftJson);
        } catch (Exception error) {
            result.Issues.Add(DatamodelIssue.Error("invalid-json", "The draft is not a valid datamodel: " + error.Message));
            return result;
        }
        checkStructure(raw, result.Issues);
        if (result.HasErrors) return result;

        // the structure holds: initialize a second copy (initialization mutates) and let the model's
        // own checks have the last word on it
        Datamodel draft;
        try {
            draft = DatamodelJson.Deserialize(draftJson);
            draft.EnsureInitalization();
        } catch (RelationRulesException error) {
            foreach (var (nodeTypeId, propertyId, message) in error.Problems) result.Issues.Add(DatamodelIssue.Error("bad-relation-rules", message, nodeType: nodeTypeId, property: propertyId));
            return result;
        } catch (Exception error) {
            result.Issues.Add(DatamodelIssue.Error("structure", error.Message));
            return result;
        }
        result.Draft = draft;
        result.DraftChecksum = DatamodelJson.Checksum(draft);

        Datamodel active;
        try {
            active = LoadActive();
        } catch (Exception error) {
            result.Issues.Add(DatamodelIssue.Warning("active-unavailable", "The configured sources could not be loaded, so the draft is compared against an empty model: " + error.Message));
            active = new Datamodel();
            active.EnsureInitalization();
        }
        result.Active = active;
        result.ActiveChecksum = DatamodelJson.Checksum(active);

        // a renamed source reading from the folder named after it keeps reading from that folder; the
        // plan, the dry run and the settings written at activation all see the path it is given
        DatamodelSourceWriter.KeepDefaultPaths(DatamodelSourceWriter.DefaultPaths(active.Sources), draft.Sources);
        var plan =DatamodelSourceWriter.Plan(active, draft, _server.RootDataFolderPath, id => _server.TryGetIO(id, out var io) ? io : null);
        result.Plan = plan;
        result.Issues.AddRange(plan.Issues);
        if (plan.SettingsChange) {
            var overlay = _server.ConfigurationOverlay;
            if (overlay != null && overlay.IsOverridden(Settings.SettingsOverlay.OverridePath(_container.Settings.Id, "DatamodelSources"), out _)) {
                result.Issues.Add(DatamodelIssue.Error("sources-locked", "The model source list of this database is set by the " + overlay.SectionName
                    + " configuration section, so sources cannot be added, removed or changed from here. "));
            }
        }
        checkBackingClasses(draft, result.Issues);
        checkDataImpact(active, draft, result.Issues);
        checkOverridesAndText(draftJson, draft, active, plan, result);
        if (!result.HasErrors && dryRun) {
            try {
                dryRunCompile(draft, plan, result.Issues);
                result.Compiled = true;
            } catch (Exception error) {
                result.Issues.Add(DatamodelIssue.Error("compile", error.Message));
            }
        }
        return result;
    }

    // ---- structure ----

    static readonly HashSet<string> csharpKeywords = new(StringComparer.Ordinal) {
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal","default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for","foreach","goto","if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object","operator","out","override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc","static","string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual","void","volatile","while",
    };
    /// <summary>A C# identifier: what a type, property or relation name has to be to end up in generated code.</summary>
    public static bool IsValidIdentifier(string? name) {
        if (string.IsNullOrEmpty(name)) return false;
        if (!(char.IsLetter(name[0]) || name[0] == '_')) return false;
        for (var i = 1; i < name.Length; i++) if (!(char.IsLetterOrDigit(name[i]) || name[i] == '_')) return false;
        return !csharpKeywords.Contains(name);
    }
    static bool isValidNamespace(string? ns) => string.IsNullOrEmpty(ns) || ns.Split('.').All(IsValidIdentifier);

    /// <summary>The checks that need nothing but the draft itself: names, references, value rules.</summary>
    public static List<DatamodelIssue> CheckStructure(Datamodel dm) {
        var issues = new List<DatamodelIssue>();
        checkStructure(dm, issues);
        return issues;
    }
    // What a type replaces where nodes are made (NodeTypeModel.ReplaceType): as the datamodel itself checks it when
    // it is initialized, said here as issues, so a model that would not open is not activated.
    static void checkReplacedType(NodeTypeModel t, List<NodeTypeModel> types, List<DatamodelIssue> issues) {
        var named = t.ReplaceType?.Trim();
        if (string.IsNullOrEmpty(named)) return;
        void error(string text) => issues.Add(DatamodelIssue.Error("bad-replaced-type", t.FullName + " replaces \"" + named + "\": " + text, nodeType: t.Id));
        List<NodeTypeModel> found = Guid.TryParse(named, out var id) ? [.. types.Where(o => o.Id == id)]
            : [.. types.Where(o => string.Equals(o.FullName, named, StringComparison.OrdinalIgnoreCase))];
        if (found.Count == 0 && !Guid.TryParse(named, out _)) found = [.. types.Where(o => string.Equals(o.CodeName, named, StringComparison.OrdinalIgnoreCase))];
        if (found.Count == 0) { error("no node type of the model has that id or name."); return; }
        if (found.Count > 1) { error("more than one node type has that name. Give the full name or the id."); return; }
        var replaced = found[0];
        if (replaced.Id == t.Id) { error("a type cannot replace itself."); return; }
        var byId = types.ToDictionary(o => o.Id);
        var inherited = new HashSet<Guid>();
        void walk(NodeTypeModel o) { foreach (var p in o.Parents) if (inherited.Add(p) && byId.TryGetValue(p, out var parent)) walk(parent); }
        walk(t);
        if (!inherited.Contains(replaced.Id)) error("it must inherit from or implement " + replaced.FullName + ", as a node made in place of that type's must be of that type too.");
        if (t.IsInnerNode != replaced.IsInnerNode) error("only one of the two is an inner node type.");
        var other = types.FirstOrDefault(o => o.Id != t.Id && !string.IsNullOrWhiteSpace(o.ReplaceType) && (Guid.TryParse(o.ReplaceType.Trim(), out var oid) ? oid == replaced.Id
            : string.Equals(o.ReplaceType.Trim(), replaced.FullName, StringComparison.OrdinalIgnoreCase) || string.Equals(o.ReplaceType.Trim(), replaced.CodeName, StringComparison.OrdinalIgnoreCase)));
        if (other != null) error(other.FullName + " replaces " + replaced.FullName + " too. A type is replaced by one type at most.");
    }
    static void checkStructure(Datamodel dm, List<DatamodelIssue> issues) {
        var types = dm.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId).ToList();
        var byFullName = new Dictionary<string, List<NodeTypeModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in types) {
            if (t.Id == Guid.Empty) issues.Add(DatamodelIssue.Error("missing-id", "A node type (" + t.CodeName + ") has no id.", nodeType: t.Id));
            if (!IsValidIdentifier(t.CodeName)) issues.Add(DatamodelIssue.Error("invalid-name", "\"" + t.CodeName + "\" is not a valid type name. Use letters, digits and underscores, starting with a letter.", nodeType: t.Id));
            if (!isValidNamespace(t.Namespace)) issues.Add(DatamodelIssue.Error("invalid-namespace", "The namespace \"" + t.Namespace + "\" of " + t.CodeName + " is not valid.", nodeType: t.Id));
            if (!byFullName.TryGetValue(t.FullName, out var list)) byFullName[t.FullName] = list = [];
            list.Add(t);
            if (t.MaxNoInstances < 0 || t.MaxNoInstances < t.MinNoInstances) issues.Add(DatamodelIssue.Error("bad-range", t.FullName + ": the maximum number of instances cannot be negative or below the minimum.", nodeType: t.Id));
            if (!string.IsNullOrWhiteSpace(t.Icon) && !Icons.IconLibrary.IsValid(t.Icon, out var iconProblem)) issues.Add(DatamodelIssue.Error("bad-icon", t.FullName + ": " + iconProblem, nodeType: t.Id));
            checkReplacedType(t, types, issues);
            if (t.IsAbstract && !types.Any(o => o.Parents.Contains(t.Id))) issues.Add(DatamodelIssue.Warning("abstract-without-descendants", t.FullName
                + " is abstract, and no type inherits from it, so no node can be made of it. Give it a type that inherits from it, or make it concrete.", nodeType: t.Id));
        }
        foreach (var (name, list) in byFullName.Where(kv => kv.Value.Count > 1)) {
            foreach (var t in list) issues.Add(DatamodelIssue.Error("duplicate-type", "Two node types have the full name " + name + ". Rename one of them or give them different namespaces.", nodeType: t.Id));
        }
        // inheritance
        foreach (var t in types) {
            foreach (var parentId in t.Parents.Where(p => p != NodeConstants.BaseNodeTypeId)) {
                if (!dm.NodeTypes.TryGetValue(parentId, out var parent)) {
                    issues.Add(DatamodelIssue.Error("missing-parent", t.FullName + " inherits from a type (" + parentId + ") that is not in the model.", nodeType: t.Id));
                    continue;
                }
                if (parentId == t.Id) issues.Add(DatamodelIssue.Error("self-parent", t.FullName + " inherits from itself.", nodeType: t.Id));
                if (!parent.CanInherit) issues.Add(DatamodelIssue.Error("struct-parent", t.FullName + " inherits from " + parent.FullName + ", which is a struct and cannot be inherited.", nodeType: t.Id));
                if (t.ModelType == ModelType.Interface && parent.ModelType != ModelType.Interface)
                    issues.Add(DatamodelIssue.Error("interface-parent", "The interface " + t.FullName + " inherits from " + parent.FullName + ", which is not an interface.", nodeType: t.Id));
                if (t.ModelType == ModelType.Class && parent.ModelType == ModelType.Record || t.ModelType == ModelType.Record && parent.ModelType == ModelType.Class)
                    issues.Add(DatamodelIssue.Error("class-record-parent", t.FullName + " (" + t.ModelType.ToString().ToLower() + ") cannot inherit from " + parent.FullName + " (" + parent.ModelType.ToString().ToLower() + "): a class and a record cannot inherit from each other.", nodeType: t.Id));
            }
            var concreteParents = t.Parents.Where(p => p != NodeConstants.BaseNodeTypeId && dm.NodeTypes.TryGetValue(p, out var pt) && pt.ModelType != ModelType.Interface).ToList();
            if (concreteParents.Count > 1) issues.Add(DatamodelIssue.Error("multiple-base-classes", t.FullName + " inherits from more than one class (" + string.Join(", ", concreteParents.Select(p => dm.NodeTypes[p].CodeName)) + "). A type can extend one class and implement any number of interfaces.", nodeType: t.Id));
            if (t.ModelType == ModelType.Struct && t.Parents.Any(p => p != NodeConstants.BaseNodeTypeId && dm.NodeTypes.TryGetValue(p, out var pt) && pt.ModelType != ModelType.Interface))
                issues.Add(DatamodelIssue.Error("struct-inherits", t.FullName + " is a struct and cannot inherit from a class.", nodeType: t.Id));
            if (hasCycle(dm, t)) issues.Add(DatamodelIssue.Error("inheritance-cycle", t.FullName + " is part of an inheritance cycle.", nodeType: t.Id));
        }
        // properties
        var propertyOwners = new Dictionary<Guid, NodeTypeModel>();
        foreach (var t in types) {
            var names = new Dictionary<string, PropertyModel>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in t.Properties.Values) {
                if (!IsValidIdentifier(p.CodeName)) issues.Add(DatamodelIssue.Error("invalid-name", "\"" + p.CodeName + "\" on " + t.CodeName + " is not a valid property name.", nodeType: t.Id, property: p.Id));
                if (!names.TryAdd(p.CodeName, p)) issues.Add(DatamodelIssue.Error("duplicate-property", t.FullName + " has two properties named " + p.CodeName + " (names are compared case-insensitively).", nodeType: t.Id, property: p.Id));
                if (propertyOwners.TryGetValue(p.Id, out var other)) issues.Add(DatamodelIssue.Error("duplicate-property-id", "The properties " + other.CodeName + "." + other.Properties[p.Id].CodeName + " and " + t.CodeName + "." + p.CodeName + " have the same id " + p.Id + ". Property ids must be unique across the model.", nodeType: t.Id, property: p.Id));
                else propertyOwners[p.Id] = t;
                if (string.Equals(p.CodeName, t.CodeName, StringComparison.Ordinal)) issues.Add(DatamodelIssue.Error("property-named-as-type", t.CodeName + "." + p.CodeName + ": a member cannot have the same name as its type.", nodeType: t.Id, property: p.Id));
                if (p.Id != NodeConstants.NamePropertyId && string.Equals(p.CodeName, "Name", StringComparison.OrdinalIgnoreCase) && !t.IsInnerNode)
                    issues.Add(DatamodelIssue.Warning("own-name", t.FullName + "." + p.CodeName + " is a property of its own, not the node's name: lists show, sort and search nodes by IName.Name. "
                        + "Inherit IName instead, and read what is stored with [FormerProperty(\"" + p.Id + "\", nameof(IName.Name))].", nodeType: t.Id, property: p.Id));
                checkProperty(dm, t, p, issues);
            }
        }
        // relations
        var relationNames = new Dictionary<string, RelationModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in dm.Relations.Values) {
            if (!IsValidIdentifier(r.CodeName)) issues.Add(DatamodelIssue.Error("invalid-name", "\"" + r.CodeName + "\" is not a valid relation name.", relation: r.Id));
            if (!isValidNamespace(r.Namespace)) issues.Add(DatamodelIssue.Error("invalid-namespace", "The namespace \"" + r.Namespace + "\" of the relation " + r.CodeName + " is not valid.", relation: r.Id));
            if (!relationNames.TryAdd(r.FullName(), r)) issues.Add(DatamodelIssue.Error("duplicate-relation", "Two relations have the full name " + r.FullName() + ".", relation: r.Id));
            if (byFullName.ContainsKey(r.FullName())) issues.Add(DatamodelIssue.Error("relation-named-as-type", "The relation " + r.FullName() + " has the same full name as a node type.", relation: r.Id));
            if (r.SourceTypes.Count == 0) issues.Add(DatamodelIssue.Error("relation-no-source", "The relation " + r.CodeName + " has no source type.", relation: r.Id));
            if (r.TargetTypes.Count == 0) issues.Add(DatamodelIssue.Error("relation-no-target", "The relation " + r.CodeName + " has no target type.", relation: r.Id));
            foreach (var id in r.SourceTypes.Concat(r.TargetTypes)) {
                if (!dm.NodeTypes.ContainsKey(id)) issues.Add(DatamodelIssue.Error("relation-missing-type", "The relation " + r.CodeName + " refers to a type (" + id + ") that is not in the model.", relation: r.Id));
            }
        }
    }
    static void checkProperty(Datamodel dm, NodeTypeModel t, PropertyModel p, List<DatamodelIssue> issues) {
        string where = t.CodeName + "." + p.CodeName;
        switch (p) {
            case ReferencePropertyModel rp:
                foreach (var id in rp.NodeTypes) if (!dm.NodeTypes.ContainsKey(id)) issues.Add(DatamodelIssue.Error("missing-reference-type", where + " refers to a node type (" + id + ") that is not in the model.", nodeType: t.Id, property: p.Id));
                if (rp.NodeTypes.Count == 0 && (rp.NodeTypesNames == null || rp.NodeTypesNames.Count == 0)) issues.Add(DatamodelIssue.Error("reference-no-type", where + " does not say which node types it can refer to.", nodeType: t.Id, property: p.Id));
                break;
            case ReferencesPropertyModel rsp:
                foreach (var id in rsp.NodeTypes) if (!dm.NodeTypes.ContainsKey(id)) issues.Add(DatamodelIssue.Error("missing-reference-type", where + " refers to a node type (" + id + ") that is not in the model.", nodeType: t.Id, property: p.Id));
                if (rsp.NodeTypes.Count == 0 && (rsp.NodeTypesNames == null || rsp.NodeTypesNames.Count == 0)) issues.Add(DatamodelIssue.Error("reference-no-type", where + " does not say which node types it can refer to.", nodeType: t.Id, property: p.Id));
                break;
            case EmbeddedPropertyModel ep:
                foreach (var id in ep.InnerNodeTypes) if (!dm.NodeTypes.ContainsKey(id)) issues.Add(DatamodelIssue.Error("missing-inner-type", where + " embeds a node type (" + id + ") that is not in the model.", nodeType: t.Id, property: p.Id));
                if (ep.InnerNodeTypes.Count == 0 && (ep.InnerNodeTypesNames == null || ep.InnerNodeTypesNames.Count == 0)) issues.Add(DatamodelIssue.Error("embedded-no-type", where + " does not say which inner node type it embeds.", nodeType: t.Id, property: p.Id));
                break;
            case RelationPropertyModel rlp:
                if (rlp.RelationId != Guid.Empty && !dm.Relations.ContainsKey(rlp.RelationId)) issues.Add(DatamodelIssue.Error("missing-relation", where + " uses a relation (" + rlp.RelationId + ") that is not in the model.", nodeType: t.Id, property: p.Id));
                if (rlp.NodeTypeOfRelated != Guid.Empty && !dm.NodeTypes.ContainsKey(rlp.NodeTypeOfRelated)) issues.Add(DatamodelIssue.Error("missing-related-type", where + " points at a node type (" + rlp.NodeTypeOfRelated + ") that is not in the model.", nodeType: t.Id, property: p.Id));
                break;
            case StringPropertyModel sp:
                if (sp.MinLength < 0 || sp.MaxLength < sp.MinLength) {
                    issues.Add(DatamodelIssue.Error("bad-range", where + ": the length range is not valid (minimum " + sp.MinLength + ", maximum " + sp.MaxLength + ").", nodeType: t.Id, property: p.Id));
                } else {
                    var defaultLength = (sp.DefaultValue ?? "").Length;
                    // an empty default under a minimum is how a value is made required, so not a warning
                    if (defaultLength < sp.MinLength)
                        issues.Add(DatamodelIssue.Info("default-not-legal", where + ": the default value is shorter than the minimum length, so a node has to be given a value before it can be saved.", nodeType: t.Id, property: p.Id));
                    else if (defaultLength > sp.MaxLength)
                        issues.Add(DatamodelIssue.Warning("default-not-legal", where + ": the default value is longer than the maximum length, so a node that keeps it cannot be saved.", nodeType: t.Id, property: p.Id));
                }
                if (sp.MinWordLength < 0 || sp.MaxWordLength < sp.MinWordLength)
                    issues.Add(DatamodelIssue.Error("bad-range", where + ": the indexed word lengths are not valid (shortest " + sp.MinWordLength + ", longest " + sp.MaxWordLength + ").", nodeType: t.Id, property: p.Id));
                if (sp.IndexedBySemantic && !sp.IndexedByWords) issues.Add(DatamodelIssue.Warning("semantic-without-words", where + " is in the semantic index but not the word index; searches will only find it through similarity.", nodeType: t.Id, property: p.Id));
                if (!string.IsNullOrEmpty(sp.RegularExpression)) {
                    try {
                        _ = new System.Text.RegularExpressions.Regex(sp.RegularExpression);
                        // often meant (a pattern that refuses the empty default makes the value required), so not a warning
                        if (!System.Text.RegularExpressions.Regex.IsMatch(sp.DefaultValue ?? "", sp.RegularExpression))
                            issues.Add(DatamodelIssue.Info("default-not-legal", where + ": the default value does not match the pattern, so a node has to be given a value before it can be saved.", nodeType: t.Id, property: p.Id));
                    } catch (ArgumentException error) {
                        issues.Add(DatamodelIssue.Error("bad-pattern", where + ": " + RegularExpressionErrors.Describe(error), nodeType: t.Id, property: p.Id));
                    }
                }
                if (sp.LegalValues != null && !string.IsNullOrEmpty(sp.DefaultValue) && !sp.LegalValues.Contains(sp.DefaultValue, StringComparer.Ordinal))
                    issues.Add(DatamodelIssue.Warning("default-not-legal", where + ": the default value is not one of the legal values, so a node that keeps it cannot be saved.", nodeType: t.Id, property: p.Id));
                if (!string.IsNullOrEmpty(sp.LegalCharacters)) {
                    var illegalInDefault = illegalCharacters(sp.DefaultValue ?? "", sp.LegalCharacters);
                    if (illegalInDefault.Length > 0)
                        issues.Add(DatamodelIssue.Warning("default-not-legal", where + ": the default value contains characters that are not among the legal characters (" + illegalInDefault + "), so a node that keeps it cannot be saved.", nodeType: t.Id, property: p.Id));
                    var unreachableByCharacters = (sp.LegalValues ?? []).Where(v => illegalCharacters(v, sp.LegalCharacters).Length > 0).ToArray();
                    if (unreachableByCharacters.Length > 0)
                        issues.Add(DatamodelIssue.Warning("legal-value-unreachable", where + ": the legal value" + (unreachableByCharacters.Length == 1 ? " " : "s ") + string.Join(", ", unreachableByCharacters.Select(v => "\"" + v + "\""))
                            + " contain characters that are not among the legal characters, so no node can be given " + (unreachableByCharacters.Length == 1 ? "it." : "them."), nodeType: t.Id, property: p.Id));
                }
                var changedByTransforms = (sp.LegalValues ?? []).Where(v => !string.Equals(sp.ApplyTransforms(v), v, StringComparison.Ordinal)).ToArray();
                if (changedByTransforms.Length > 0)
                    issues.Add(DatamodelIssue.Warning("legal-value-unreachable", where + ": the legal value" + (changedByTransforms.Length == 1 ? " " : "s ") + string.Join(", ", changedByTransforms.Select(v => "\"" + v + "\""))
                        + " would be changed by trimming or by the case change before it is checked, so no node can be given " + (changedByTransforms.Length == 1 ? "it." : "them."), nodeType: t.Id, property: p.Id));
                if (!string.IsNullOrWhiteSpace(sp.RegularExpressionMessage) && string.IsNullOrEmpty(sp.RegularExpression))
                    issues.Add(DatamodelIssue.Info("message-without-pattern", where + " has a pattern message but no pattern, so the message is never shown.", nodeType: t.Id, property: p.Id));
                break;
            case PasswordPropertyModel pw:
                if (!pw.AllowHashed && !pw.AllowEncrypted && !pw.AllowPlainText)
                    issues.Add(DatamodelIssue.Error("password-no-storage", where + " allows no way of keeping a password: allow it hashed, encrypted or as plain text.", nodeType: t.Id, property: p.Id));
                if (pw.MinLength < 1 || pw.MaxLength < pw.MinLength)
                    issues.Add(DatamodelIssue.Error("bad-range", where + ": the length range is not valid (minimum " + pw.MinLength + ", maximum " + pw.MaxLength + "). A password has at least one character.", nodeType: t.Id, property: p.Id));
                if (RegularExpressionErrors.Validate(pw.RegularExpression) is string passwordPatternError)
                    issues.Add(DatamodelIssue.Error("bad-pattern", where + ": " + passwordPatternError, nodeType: t.Id, property: p.Id));
                if (!string.IsNullOrWhiteSpace(pw.RegularExpressionMessage) && string.IsNullOrEmpty(pw.RegularExpression))
                    issues.Add(DatamodelIssue.Info("message-without-pattern", where + " has a pattern message but no pattern, so the message is never shown.", nodeType: t.Id, property: p.Id));
                if (pw.Indexed || pw.UniqueValues)
                    issues.Add(DatamodelIssue.Error("password-indexed", where + " is a password, which is never indexed nor unique: a query can only ask whether it is set.", nodeType: t.Id, property: p.Id));
                if (pw.CultureSensitive || pw.CultureSpecific)
                    issues.Add(DatamodelIssue.Error("password-culture", where + " is a password, which is one for every culture.", nodeType: t.Id, property: p.Id));
                if (t.IsInnerNode || dm.Properties.Values.OfType<EmbeddedPropertyModel>().Any(e => e.InnerNodeTypes.Contains(t.Id)))
                    issues.Add(DatamodelIssue.Error("password-inner-node", where + " is a password on a type kept inside another node's embedded property, where a password cannot be set.", nodeType: t.Id, property: p.Id));
                if (pw.AllowPlainText)
                    issues.Add(DatamodelIssue.Warning("password-plain-text", where + " allows passwords kept as plain text: whoever can read the database files, its backups or its log can read them.", nodeType: t.Id, property: p.Id));
                break;
            case IntegerPropertyModel ip:
                if (ip.MinValue > ip.MaxValue) issues.Add(DatamodelIssue.Error("bad-range", where + ": the minimum is above the maximum.", nodeType: t.Id, property: p.Id));
                if (ip.IsEnum && string.IsNullOrEmpty(ip.FullEnumTypeName) && (ip.LegalValues == null || ip.LegalValues.Length == 0)) issues.Add(DatamodelIssue.Warning("enum-without-values", where + " is an enum without an enum type or a list of legal values.", nodeType: t.Id, property: p.Id));
                if (!ip.IsEnum && ip.LegalValues != null && !ip.LegalValues.Contains(ip.DefaultValue))
                    issues.Add(DatamodelIssue.Warning("default-not-legal", where + ": the default value is not one of the legal values, so a node that keeps it cannot be saved.", nodeType: t.Id, property: p.Id));
                break;
        }
    }
    static bool hasCycle(Datamodel dm, NodeTypeModel start) {
        var seen = new HashSet<Guid>();
        var stack = new Stack<Guid>(start.Parents);
        while (stack.Count > 0) {
            var id = stack.Pop();
            if (id == start.Id) return true;
            if (!seen.Add(id) || !dm.NodeTypes.TryGetValue(id, out var t)) continue;
            foreach (var p in t.Parents) stack.Push(p);
        }
        return false;
    }

    // ---- what the stored data feels ----

    // whether the draft holds the values to a pattern or a list they were not held to before (a rule taken away is no news)
    static bool valueRulesChange(PropertyModel a, PropertyModel d) => (a, d) switch {
        (StringPropertyModel sa, StringPropertyModel sd) =>
            !string.IsNullOrEmpty(sd.RegularExpression) && !string.Equals(sa.RegularExpression, sd.RegularExpression, StringComparison.Ordinal)
            || sd.LegalValues != null && !sameList(sa.LegalValues, sd.LegalValues)
            || !string.IsNullOrEmpty(sd.LegalCharacters) && !string.Equals(sa.LegalCharacters, sd.LegalCharacters, StringComparison.Ordinal)
            || sd.UniqueValues && !sd.CaseSensitive && (sa.CaseSensitive || !sa.UniqueValues),
        (IntegerPropertyModel ia, IntegerPropertyModel id) => !id.IsEnum && id.LegalValues != null && (ia.IsEnum || !sameList(ia.LegalValues, id.LegalValues)),
        _ => false,
    };
    static bool valueTransformsChange(PropertyModel a, PropertyModel d)
        => a is StringPropertyModel sa && d is StringPropertyModel sd && (sd.Trim && !sa.Trim || sd.CaseTransform != CaseTransform.NoTransform && sd.CaseTransform != sa.CaseTransform);
    static string illegalCharacters(string value, string legalCharacters)
        => string.Join(" ", value.Where(c => !legalCharacters.Contains(c)).Distinct().Select(c => c == ' ' ? "space" : "\"" + c + "\""));
    static bool sameList<T>(T[]? a, T[]? b) => a == null ? b == null : b != null && a.SequenceEqual(b);

    // how many nodes a type has (descendants included), -1 when the database is closed or cannot say
    long countNodes(Guid typeId) {
        var store = _container.IsOpen() ? _container.Store : null;
        if (store == null) return -1;
        try { return store.QueryType(typeId, countContext).Count(); } catch { return -1; }
    }
    void checkDataImpact(Datamodel active, Datamodel draft, List<DatamodelIssue> issues) {
        long count(Guid typeId) => countNodes(typeId);
        string nodes(long n) => n < 0 ? "nodes" : n == 1 ? "1 node" : n + " nodes";
        foreach (var a in active.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId)) {
            if (!draft.NodeTypes.TryGetValue(a.Id, out var d)) {
                var n = count(a.Id);
                if (n != 0) issues.Add(DatamodelIssue.Warning("type-removed", "The type " + a.FullName + " is removed. " + (n > 0 ? nodes(n) + " of this type stay in the database as nodes without a type, and their property values are no longer readable." : "Nodes of this type would lose their type and their property values."), nodeType: a.Id));
                else issues.Add(DatamodelIssue.Info("type-removed", "The type " + a.FullName + " is removed; it has no nodes.", nodeType: a.Id));
                continue;
            }
            if (!string.Equals(a.FullName, d.FullName, StringComparison.Ordinal)) issues.Add(DatamodelIssue.Info("type-renamed", a.FullName + " is renamed to " + d.FullName + ". The id is kept, so its nodes follow.", nodeType: a.Id));
            if (a.ModelType != d.ModelType) issues.Add(DatamodelIssue.Warning("type-kind-changed", d.FullName + " changes from " + a.ModelType.ToString().ToLower() + " to " + d.ModelType.ToString().ToLower() + "; application code that uses the type has to follow.", nodeType: a.Id));
            // what may be made is checked when a node is made, never on the nodes already there
            if (d.IsAbstract && !a.IsAbstract) issues.Add(DatamodelIssue.Info("type-abstract", d.FullName + " becomes abstract: no new node can be made of the type itself, only of the types inheriting from it. "
                + "Nodes of it already there stay as they are.", nodeType: a.Id));
            if (d.IsInnerNode && !a.IsInnerNode) issues.Add(DatamodelIssue.Info("type-inner-node", d.FullName + " becomes an inner node type: a new node of it can only be made inside an embedded property, "
                + "and the query page no longer lists the type. Nodes of it already there stay as they are.", nodeType: a.Id));
            long typeCount = -2; // counted on first need
            // instance limits are checked when a transaction moves the count, never on the nodes already there
            if (d.MaxNoInstances < a.MaxNoInstances || d.MinNoInstances > a.MinNoInstances) {
                if (typeCount == -2) typeCount = count(a.Id);
                if (typeCount > d.MaxNoInstances) issues.Add(DatamodelIssue.Warning("over-max-instances", d.FullName + " has " + nodes(typeCount) + ", more than the new maximum of " + d.MaxNoInstances
                    + ". They stay, but no node of the type can be added until there are fewer.", nodeType: a.Id));
                else if (typeCount >= 0 && typeCount < d.MinNoInstances) issues.Add(DatamodelIssue.Info("under-min-instances", d.FullName + " has " + nodes(typeCount) + ", fewer than the new minimum of " + d.MinNoInstances
                    + ". Nodes can still be added, but none can be deleted until there are at least that many.", nodeType: a.Id));
            }
            foreach (var ap in a.Properties.Values) {
                if (!d.Properties.TryGetValue(ap.Id, out var dp)) {
                    if (draft.Properties.ContainsKey(ap.Id)) continue; // moved to another type: the owner check below reports if that is a problem
                    if (typeCount == -2) typeCount = count(a.Id);
                    if (typeCount != 0) issues.Add(DatamodelIssue.Warning("property-removed", "The property " + a.CodeName + "." + ap.CodeName + " is removed; its values on " + nodes(typeCount) + " are dropped at the next log rewrite.", nodeType: a.Id, property: ap.Id));
                    else issues.Add(DatamodelIssue.Info("property-removed", "The property " + a.CodeName + "." + ap.CodeName + " is removed; the type has no nodes.", nodeType: a.Id, property: ap.Id));
                    continue;
                }
                if (ap.PropertyType != dp.PropertyType) {
                    if (typeCount == -2) typeCount = count(a.Id);
                    issues.Add(DatamodelIssue.Warning("property-type-changed", a.CodeName + "." + ap.CodeName + " changes from " + ap.PropertyType + " to " + dp.PropertyType + "; existing values" + (typeCount > 0 ? " on " + nodes(typeCount) : "") + " are converted where possible and dropped otherwise.", nodeType: a.Id, property: ap.Id));
                } else if (!string.Equals(ap.CodeName, dp.CodeName, StringComparison.Ordinal)) {
                    issues.Add(DatamodelIssue.Info("property-renamed", a.CodeName + "." + ap.CodeName + " is renamed to " + dp.CodeName + ". The id is kept, so the values follow.", nodeType: a.Id, property: ap.Id));
                }
                if (ap.PropertyType == dp.PropertyType && valueRulesChange(ap, dp)) {
                    if (typeCount == -2) typeCount = count(a.Id);
                    if (typeCount != 0) issues.Add(DatamodelIssue.Info("rules-change", "The rules for the values of " + d.CodeName + "." + dp.CodeName + " change. The values already stored"
                        + (typeCount > 0 ? " on " + nodes(typeCount) : "") + " are not checked again, but a node whose value breaks the new rule cannot be saved until the value is changed.", nodeType: a.Id, property: ap.Id));
                }
                if (ap.PropertyType == dp.PropertyType && valueTransformsChange(ap, dp)) {
                    if (typeCount == -2) typeCount = count(a.Id);
                    if (typeCount != 0) issues.Add(DatamodelIssue.Info("transforms-change", "Values written to " + d.CodeName + "." + dp.CodeName + " are trimmed or change case from now on. The values already stored"
                        + (typeCount > 0 ? " on " + nodes(typeCount) : "") + " stay as they are until their node is saved again.", nodeType: a.Id, property: ap.Id));
                }
            }
        }
        foreach (var ar in active.Relations.Values) {
            if (!draft.Relations.ContainsKey(ar.Id)) issues.Add(DatamodelIssue.Warning("relation-removed", "The relation " + ar.FullName() + " is removed; every link it holds is dropped.", relation: ar.Id));
            else if (draft.Relations[ar.Id].RelationType != ar.RelationType) issues.Add(DatamodelIssue.Warning("relation-kind-changed", "The relation " + ar.FullName() + " changes from " + ar.RelationType + " to " + draft.Relations[ar.Id].RelationType + "; links that break the new cardinality are dropped.", relation: ar.Id));
        }
    }
    // index settings that force a rebuild of the state and indexes at the next open, compared as the
    // store sees them: an override, or a type asking for the index of a property it inherits, counts as
    // much as the source
    void checkIndexChanges(Datamodel effectiveActive, Datamodel effectiveDraft, List<DatamodelIssue> issues) {
        if (!_container.IsOpen()) return;
        static HashSet<string> indexes(Datamodel dm) {
            var set = new HashSet<string>();
            foreach (var p in dm.Properties.Values) {
                if (p.Indexed || p.UniqueValues) set.Add(p.Id + ":value");
                if (p is StringPropertyModel s && s.IndexedByWords) set.Add(p.Id + ":words");
                if (p is StringPropertyModel t && t.IndexedBySemantic) set.Add(p.Id + ":semantic");
            }
            return set;
        }
        var before = indexes(effectiveActive);
        var after = indexes(effectiveDraft);
        if (before.SetEquals(after)) return;
        var added = after.Count(i => !before.Contains(i));
        var removed = before.Count(i => !after.Contains(i));
        issues.Add(DatamodelIssue.Info("indexes-change", "The property indexes change (" + (added > 0 ? added + " added" : "") + (added > 0 && removed > 0 ? ", " : "") + (removed > 0 ? removed + " removed" : "") + "). "
            + "The database rebuilds its state and indexes from the log when it opens with the new model, which takes a while on a large database."));
    }

    // A limit holds for new links alone, so one the links there are already break would be true of some nodes and not of others.
    void checkRelationLimits(Datamodel active, Datamodel draft, List<DatamodelIssue> issues) {
        foreach (var d in draft.Relations.Values) {
            if (!active.Relations.TryGetValue(d.Id, out var a) || a.RelationType != d.RelationType) continue; // new, or said already
            var noCycles = d.DisallowCircularReferences && !a.DisallowCircularReferences;
            var (to, from) = (d.MaxCountTo < a.MaxCountTo ? d.MaxCountTo : int.MaxValue, d.MaxCountFrom < a.MaxCountFrom ? d.MaxCountFrom : int.MaxValue);
            if (!noCycles && to == int.MaxValue && from == int.MaxValue) continue;
            if (to < 1 || from < 1) {
                issues.Add(DatamodelIssue.Error("bad-range", d.FullName() + ": a limit of less than one link leaves nothing that can be linked. ", relation: d.Id));
                continue;
            }
            if (!_container.IsOpen() || _container.Store is not { } store) {
                issues.Add(DatamodelIssue.Warning("relation-limits-unknown", "The limits of " + d.FullName() + " get tighter, but the database is closed, so its links were not counted. "
                    + "Links that break a limit stay as they are: it holds for new ones. ", relation: d.Id));
                continue;
            }
            foreach (var b in store.Datastore.GetRelationLimitBreaks(d.Id, to, from, noCycles)) {
                var names = string.Join(", ", b.Nodes.Select(id => store.Datastore.TryGet(id, out var n, countContext) && NodeName.Of(n) is { Length: > 0 } name ? "\u201c" + name + "\u201d" : id.ToString()));
                issues.Add(DatamodelIssue.Error("relation-limit-broken", b.Limit == nameof(RelationModel.DisallowCircularReferences)
                    ? d.FullName() + " cannot be without cycles yet: " + (b.Count == 1 ? "1 link makes a node reach itself, from " : b.Count + " links make a node reach itself, such as from ") + names + ". Take "
                        + (b.Count == 1 ? "it" : "them") + " away first. "
                    : d.FullName() + " cannot have a limit of " + (d.RelationType == RelationType.ManyMany ? count(Math.Min(to, from), "link") + " for each node"
                            : b.Limit == nameof(RelationModel.MaxCountTo) ? count(to, "target") + " for each source" : count(from, "source") + " for each target")
                        + " yet: " + (b.Count == 1 ? "1 node has more, " : b.Count + " nodes have more, such as ") + names + ". Take links away first, or set a higher limit. ", relation: d.Id));
            }
        }
        static string count(int n, string what) => n + " " + what + (n == 1 ? "" : "s");
    }

    // ---- the database's overrides, and what the text index makes of the draft ----

    void checkOverridesAndText(string draftJson, Datamodel draft, Datamodel active, SourceWritePlan plan, DatamodelValidation result) {
        var issues = result.Issues;
        // what the draft overrides differently from the SETTINGS file is written to the DATA file; the
        // SETTINGS one, part of the application, is only ever written by moving overrides into it
        var file = _container.OverridesFile;
        PlannedFile? planned;
        try {
            planned = file.Plan(_server, active.Overrides, draft.Overrides, draft);
        } catch (Exception error) {
            issues.Add(DatamodelIssue.Error("overrides", error.Message));
            return;
        }
        if (planned != null && !file.CanWrite) {
            // nothing to write for a draft that says what the SETTINGS file says, and nothing to delete
            if (planned.Action == PlannedFileAction.Write) {
                issues.Add(DatamodelIssue.Error("overrides-nowhere", "The draft has model changes of this installation, but the database has no primary storage provider (IoDatabase) to keep them in. "
                    + "Set one in the database's settings. "));
            }
        } else if (planned != null) {
            plan.Files.Add(planned);
            plan.OverridesChange = true;
        }
        // both models as the store will see them: overrides applied, inherited switches filled in
        Datamodel effectiveDraft, effectiveActive;
        Dictionary<Guid, bool?> ownTextIndex;
        try {
            effectiveDraft = effective(draftJson, out ownTextIndex);
        } catch (Exception error) {
            issues.Add(DatamodelIssue.Error("overrides", "The draft does not initialize with its model changes applied: " + error.Message));
            return;
        }
        try {
            effectiveActive = effective(activeJson(), out _);
        } catch {
            effectiveActive = effective(DatamodelJson.Serialize(new Datamodel()), out _);
        }
        // overrides that cannot apply, base types that disagree: what is said of the active model already
        // is context, what the draft adds needs accepting
        var known = effectiveActive.OverrideNotices.ToHashSet();
        foreach (var notice in effectiveDraft.OverrideNotices) issues.Add(known.Contains(notice) ? DatamodelIssue.Info("override", notice) : DatamodelIssue.Warning("override", notice));
        checkIndexChanges(effectiveActive, effectiveDraft, issues);
        checkRelationLimits(effectiveActive, effectiveDraft, issues);
        checkTextIndexing(effectiveActive, effectiveDraft, result);
        // a type told not to be text indexed that is all the same: semantic indexing needs the text, and
        // a type that does not say otherwise has it whenever the database default turns it on
        foreach (var (typeId, own) in ownTextIndex) {
            if (own != false || !effectiveDraft.NodeTypes.TryGetValue(typeId, out var t) || t.TextIndex != true || t.Id == NodeConstants.BaseNodeTypeId) continue;
            issues.Add(DatamodelIssue.Warning("text-index-kept", t.FullName + " is set not to be text indexed, but it is semantically indexed - by itself, a base type or the database default - "
                + "and semantic indexing needs the text index, so it stays text indexed. Set Semantic index to No as well to take it out. ", nodeType: typeId));
        }
        checkDefaults(effectiveActive, effectiveDraft, issues);
    }
    // ownTextIndex: what each type itself says for TextIndex once the overrides are in, before the
    // database's defaults and the rule that semantic indexing needs the text index have had their say
    Datamodel effective(string json, out Dictionary<Guid, bool?> ownTextIndex) {
        var dm = DatamodelJson.Deserialize(json);
        dm.ApplyOverrides();
        dm.EnsureInitalization();
        ownTextIndex = dm.NodeTypes.Values.ToDictionary(t => t.Id, t => t.TextIndex);
        var local = _container.Settings.LocalSettings ?? new DataStores.SettingsLocal();
        dm.SetIndexDefaults(local.EnableTextIndexByDefault, local.EnableSemanticIndexByDefault, local.EnableInstantTextIndexingByDefault);
        return dm;
    }
    // The store indexes stored nodes by itself only when their type was not text indexed before, so a change of what goes into a type's
    // text has to be followed by indexing the type's nodes again, and a type that stops being text
    // indexed has its text taken out while the index still counts it as indexed.
    static void checkTextIndexing(Datamodel active, Datamodel draft, DatamodelValidation result) {
        var reindexed = new List<string>();
        var off = new List<string>();
        foreach (var d in draft.NodeTypes.Values) {
            if (d.Id == NodeConstants.BaseNodeTypeId || d.IsInnerNode) continue;
            if (!active.NodeTypes.TryGetValue(d.Id, out var a)) continue; // a new type has no nodes yet
            if (a.TextIndex == true && d.TextIndex != true) {
                result.TextIndexOffTypes.Add(d.Id);
                off.Add(d.FullName);
            }
            if (a.SemanticIndex == true && d.SemanticIndex != true) result.Issues.Add(DatamodelIssue.Warning("semantic-index-off", "Semantic indexing is turned off for " + d.FullName
                + ". The embeddings its nodes already have stay in the semantic index, so similarity searches keep finding them until the indexes are rebuilt from scratch. ", nodeType: d.Id));
            var indexedNow = d.TextIndex == true || d.SemanticIndex == true;
            if (indexedNow && textSignature(a) != textSignature(d)) {
                result.TextReindexTypes.Add(d.Id);
                reindexed.Add(d.FullName);
            }
        }
        if (off.Count > 0) result.Issues.Add(DatamodelIssue.Info("text-index-off", "Text indexing is turned off for " + list(off) + ". " + (off.Count == 1 ? "Its" : "Their")
            + " nodes' text is taken out of the text index before the database reopens. "));
        if (reindexed.Count > 0) result.Issues.Add(DatamodelIssue.Info("text-reindex", "What goes into the text index changes for " + list(reindexed) + ". " + (reindexed.Count == 1 ? "Its" : "Their")
            + " nodes are queued for text indexing once the database opens with the new model; until the queue is through, searches may still find the old text. "));
    }
    // what decides the text a node of the type is indexed with
    static string textSignature(NodeTypeModel t) => (t.TextIndex == true) + "|" + (t.SemanticIndex == true) + "|"
        + string.Join(",", t.TextIndexProperties.Select(p => p.Id + ":" + t.GetIndexBoost(p)
            + (p is RelationPropertyModel r ? ":" + r.TextIndexRelatedContent + ":" + r.TextIndexRelatedName : "")
            + (p is FilePropertyModel f ? ":" + f.ImageMetaAnalysis + ":" + f.ImageCropModeAnalysis + ":" + f.FileTextIndexing + ":" + f.VideoAndAudioFileTextIndexing : "")));
    // A default is late bound: a node with no value stored for a property reads whatever the default is
    // now. That is the point of changing it, but it reaches nodes that already exist.
    void checkDefaults(Datamodel active, Datamodel draft, List<DatamodelIssue> issues) {
        var changes = new Dictionary<(Guid property, string from, string to), List<NodeTypeModel>>();
        foreach (var d in draft.NodeTypes.Values) {
            if (d.Id == NodeConstants.BaseNodeTypeId || !active.NodeTypes.TryGetValue(d.Id, out var a)) continue;
            foreach (var p in d.AllProperties.Values) {
                if (p.Internal || p is RelationPropertyModel or PasswordPropertyModel || !a.AllProperties.TryGetValue(p.Id, out var ap)) continue;
                if (ap.PropertyType != p.PropertyType) continue; // reported as a type change
                object? before, after;
                try { before = a.GetDefaultValue(ap); after = d.GetDefaultValue(p); } catch { continue; }
                if (Equals(before, after)) continue;
                var key = (p.Id, show(before), show(after));
                if (!changes.TryGetValue(key, out var types)) changes[key] = types = [];
                types.Add(d);
            }
        }
        foreach (var ((propertyId, from, to), types) in changes) {
            var withNodes = types.Where(t => countNodes(t.Id) != 0).ToList(); // a count that is not known counts as nodes
            if (withNodes.Count == 0) continue;
            var p = draft.Properties[propertyId];
            issues.Add(DatamodelIssue.Warning("default-changed", "The default value of " + p.CodeName + " changes from " + from + " to " + to + " for " + list(withNodes.Select(t => t.FullName))
                + ". Nodes with no value stored for it - stored before the property existed, or created without setting it - read the new default; stored values are not changed. "
                + (p.Indexed || p.UniqueValues ? "The property is indexed, and queries on it may not see the new default for those nodes until the indexes are rebuilt. " : ""),
                nodeType: withNodes[0].Id, property: propertyId));
        }
    }
    static string show(object? value) => value switch {
        null => "none",
        string s => "\"" + s + "\"",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        Array a => a.Length == 0 ? "empty" : "[" + a.Length + " values]",
        _ => value.ToString() ?? "",
    };
    static string list(IEnumerable<string> names) {
        var all = names.ToList();
        return all.Count <= 6 ? string.Join(", ", all) : string.Join(", ", all.Take(6)) + " and " + (all.Count - 6) + " more";
    }

    // ---- JSON types and the classes behind them ----

    static void checkBackingClasses(Datamodel draft, List<DatamodelIssue> issues) {
        var jsonSources = draft.Sources.Where(s => s.IsJsonFiles && s.Enabled).Select(s => s.Id).ToHashSet();
        if (jsonSources.Count == 0) return;
        foreach (var t in draft.NodeTypes.Values.Where(t => jsonSources.Contains(t.DatamodelSourceId) && t.ModelType != ModelType.Interface)) {
            // the loader's rule, so the class the open database generated for the type is not taken for one
            // the application has: it would lack every property the draft adds
            var clr = DatamodelSourceLoader.FindBackingClrType(t.FullName);
            if (clr == null) {
                // not a problem: the database generates the class when it opens (RuntimeTypeGen)
                issues.Add(DatamodelIssue.Info("no-backing-class", "The application has no class named " + t.FullName + ", so the database generates one from the model when it opens. "
                    + "The type works by name - in the admin UI, untyped queries and Create(\"" + t.CodeName + "\") - but compiled code cannot name it. "
                    + "To use it from code as a typed class, add a plain class with that full name and the same property names to the application.", nodeType: t.Id));
                continue;
            }
            var members = clr.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(p => p.Name)
                .Concat(clr.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(f => f.Name))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var p in t.Properties.Values.Where(p => !p.Internal)) {
                if (members.Contains(p.CodeName)) continue;
                var hint = members.FirstOrDefault(m => string.Equals(m, p.CodeName, StringComparison.OrdinalIgnoreCase));
                issues.Add(DatamodelIssue.Error("backing-class-member", "The class " + clr.FullName + " behind the JSON type has no member named " + p.CodeName
                    + (hint != null ? " (it has \"" + hint + "\"; names are case sensitive)" : "") + ". Add the member to the class, or remove the property. The class is compiled into the application, so the model cannot add it.", nodeType: t.Id, property: p.Id));
            }
        }
    }

    // ---- the dry run ----

    void dryRunCompile(Datamodel draft, SourceWritePlan plan, List<DatamodelIssue> issues) {
        var tempRoot = Path.Combine(Path.GetTempPath(), "RelatudeDB", "datamodel-dryrun", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            var dm = new Datamodel();
            // types of compiled sources come back from a separate probe model rather than from dm:
            // see below
            var probed = new Dictionary<Guid, NodeTypeModel>();
            var probedRelations = new Dictionary<Guid, RelationModel>();
            var rootFolder = _server.RootDataFolderPath;
            foreach (var source in draft.Sources) {
                if (source.Type == DatamodelSourceType.Code) continue; // added below by the event, like at a real open
                if (!source.Enabled) continue;
                var change = plan.Sources.FirstOrDefault(s => s.SourceId == source.Id);
                var files = plan.Files.Where(f => f.SourceId == source.Id).ToList();
                var rewritten = change != null && change.Writable && change.HasModelChanges && files.Count > 0;
                if (rewritten && change!.RequiresRebuild) {
                    // A compiled source's new code cannot stand in for the old inside this process: the
                    // application's assembly still defines the same type names, and mapper code compiled
                    // against both would find every type twice. So the generated files are compiled on
                    // their own, to prove they compile and to read back what they say, while the model
                    // keeps the types the running application has. The mapper is verified for real when
                    // the application is rebuilt and the database opens.
                    var mirrored = mirrorSource(source, files, draft, tempRoot, rootFolder);
                    var probe = new Datamodel { IsPartial = true };
                    loadMirror(probe, mirrored, rootFolder);
                    probe.EnsureInitalization();
                    foreach (var t in probe.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId)) probed[t.Id] = t;
                    foreach (var r in probe.Relations.Values) probedRelations[r.Id] = r;
                    DatamodelSourceLoader.Load(dm, source, rootFolder, id => _server.TryGetIO(id, out var io) ? io : null);
                    continue;
                }
                if (rewritten) loadMirror(dm, mirrorSource(source, files, draft, tempRoot, rootFolder), rootFolder);
                else DatamodelSourceLoader.Load(dm, source, rootFolder, id => _server.TryGetIO(id, out var io) ? io : null);
            }
            _server.RaiseEventDatamodelInit(dm, _container.Settings);
            dm.EnsureInitalization();
            try {
                MapperCompileCheck.Verify(dm);
            } catch (Exception error) when (plan.RequiresRebuild) {
                // with compiled types still the old ones, a member of another source may point at
                // something that only exists after the rebuild: worth knowing, not a reason to stop
                issues.Add(DatamodelIssue.Warning("compile-pending-rebuild", "The mapper code could not be compiled against the running application, which still has the old compiled types; "
                    + "if the failure is about the types being changed, it resolves itself with the rebuild. " + error.Message));
            }
            // the compiled sources' types come from the probe; everything else from the model
            var compiledSources = plan.Sources.Where(s => s.RequiresRebuild && s.HasModelChanges).Select(s => s.SourceId).ToHashSet();
            foreach (var (id, t) in probed) dm.NodeTypes[id] = t;
            foreach (var (id, r) in probedRelations) dm.Relations[id] = r;
            foreach (var d in draft.NodeTypes.Values.Where(t => compiledSources.Contains(t.DatamodelSourceId) && !probed.ContainsKey(t.Id))) dm.NodeTypes.Remove(d.Id);
            foreach (var d in draft.Relations.Values.Where(r => compiledSources.Contains(r.DatamodelSourceId) && !probedRelations.ContainsKey(r.Id))) dm.Relations.Remove(d.Id);
            // what came back from the files against what the draft says
            foreach (var d in draft.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId)) {
                if (!dm.NodeTypes.TryGetValue(d.Id, out var loaded)) {
                    issues.Add(DatamodelIssue.Warning("round-trip-missing", "After writing, the type " + d.FullName + " does not come back from its source. Check the source's namespace filter and file path.", nodeType: d.Id));
                    continue;
                }
                var a = DatamodelSourceWriter.Fingerprint(d);
                var b = DatamodelSourceWriter.Fingerprint(loaded);
                if (a != b) issues.Add(DatamodelIssue.Warning("round-trip-differs", "After writing, the type " + d.FullName + " comes back different from the draft: " + describeDifference(a, b) + ". The generated code cannot express this setting exactly; the written version is what the database will use.", nodeType: d.Id));
            }
            foreach (var d in draft.Relations.Values) {
                if (!dm.Relations.TryGetValue(d.Id, out var loaded)) {
                    issues.Add(DatamodelIssue.Warning("round-trip-missing", "After writing, the relation " + d.FullName() + " does not come back from its source.", relation: d.Id));
                    continue;
                }
                var a = DatamodelSourceWriter.Fingerprint(d);
                var b = DatamodelSourceWriter.Fingerprint(loaded);
                if (a != b) issues.Add(DatamodelIssue.Warning("round-trip-differs", "After writing, the relation " + d.FullName() + " comes back different from the draft: " + describeDifference(a, b) + ".", relation: d.Id));
            }
            foreach (var loaded in dm.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId && !draft.NodeTypes.ContainsKey(t.Id))) {
                issues.Add(DatamodelIssue.Warning("round-trip-extra", "After writing, the source of " + loaded.FullName + " still defines it although the draft does not have it. It is in a file the plan does not touch.", nodeType: loaded.Id));
            }
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
    /// <summary>
    /// A copy of the source's model files as they would be after the plan is applied, in the scratch
    /// folder, and a source definition reading from there - with whether those files hold C# rather
    /// than model JSON, which is how a compiled source is proved to compile without the application
    /// being rebuilt (see <see cref="loadMirror"/>). Only files that hold model types are copied: a
    /// compiled source's folder is a whole project, which could not be compiled on its own.
    /// </summary>
    static (DatamodelSource source, bool csharp) mirrorSource(DatamodelSource source, List<PlannedFile> files, Datamodel draft, string tempRoot, string rootFolder) {
        var folder = Path.Combine(tempRoot, source.Id.ToString("N"));
        Directory.CreateDirectory(folder);
        var isJson = source.IsJsonFiles;
        if (isJson && source.FileIO != null) {
            var file = Path.Combine(folder, "model.json");
            File.WriteAllText(file, files[0].Content ?? "{}");
            return (new DatamodelSource { Id = source.Id, Name = source.Name, Type = DatamodelSourceType.RuntimeTypes, Filepath = file, Enabled = true }, false);
        }
        // the files the plan leaves alone but that hold model types come along unchanged
        var written = files.Select(f => f.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string baseFolder;
        if (source.Type == DatamodelSourceType.CompiledTypes) {
            baseFolder = DatamodelSourceLoader.ResolveSourceCodeFolder(source, rootFolder)!;
        } else {
            var target = DatamodelSourceLoader.ResolveFilePath(source, rootFolder);
            baseFolder = File.Exists(target) || !Directory.Exists(target) && Path.HasExtension(target) ? Path.GetDirectoryName(target)! : target;
        }
        // a generated folder is described by the plan alone: the files the types were stamped with are
        // the ones being deleted, and copying them would declare every type twice
        var untouched = DatamodelSourceWriter.IsGeneratedFolder(source) ? [] : draft.NodeTypes.Values.Where(t => t.DatamodelSourceId == source.Id).Select(t => t.DatamodelSourceFilename)
            .Concat(draft.Relations.Values.Where(r => r.DatamodelSourceId == source.Id).Select(r => r.DatamodelSourceFilename))
            .Where(f => !string.IsNullOrEmpty(f) && !written.Contains(f!)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in untouched) {
            var from = Path.Combine(baseFolder, relative!);
            if (!File.Exists(from)) continue;
            var to = Path.Combine(folder, relative!);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, true);
        }
        foreach (var f in files) {
            var to = Path.Combine(folder, f.RelativePath);
            if (f.Action == PlannedFileAction.Delete) {
                if (File.Exists(to)) File.Delete(to);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, f.Content);
        }
        var ns = source.Namespace;
        return (new DatamodelSource {
            Id = source.Id, Name = source.Name, Enabled = true,
            Type = DatamodelSourceType.RuntimeTypes,
            Filepath = folder,
            Namespace = isJson ? null : ns,
        }, !isJson);
    }
    /// <summary>
    /// Loads a mirrored source: the JSON half goes through the ordinary loader, the C# half through the
    /// compiler. Compiling model code while the database opens is not a source kind any more - it is
    /// only this dry run, which needs to know that the code the editor is about to write compiles and
    /// says what the draft says.
    /// </summary>
    void loadMirror(Datamodel target, (DatamodelSource source, bool csharp) mirror, string rootFolder) {
        if (mirror.csharp) DatamodelSourceLoader.LoadCSharpFiles(target, mirror.source, rootFolder);
        else DatamodelSourceLoader.Load(target, mirror.source, rootFolder, id => _server.TryGetIO(id, out var io) ? io : null);
    }
    /// <summary>Which top level fields (and which properties) differ between two fingerprints, for a message.</summary>
    static string describeDifference(string a, string b) {
        try {
            using var da = JsonDocument.Parse(a);
            using var db = JsonDocument.Parse(b);
            var names = da.RootElement.EnumerateObject().Select(p => p.Name).Union(db.RootElement.EnumerateObject().Select(p => p.Name)).ToList();
            var differences = new List<string>();
            foreach (var name in names) {
                var hasA = da.RootElement.TryGetProperty(name, out var va);
                var hasB = db.RootElement.TryGetProperty(name, out var vb);
                if (hasA && hasB && va.GetRawText() == vb.GetRawText()) continue;
                if (name == "Properties" && hasA && hasB && va.ValueKind == JsonValueKind.Object && vb.ValueKind == JsonValueKind.Object) {
                    foreach (var pa in va.EnumerateObject()) {
                        if (!vb.TryGetProperty(pa.Name, out var pb)) { differences.Add("property " + codeName(pa.Value) + " missing"); continue; }
                        if (pa.Value.GetRawText() == pb.GetRawText()) continue;
                        var fields = pa.Value.EnumerateObject().Select(f => f.Name).Union(pb.EnumerateObject().Select(f => f.Name))
                            .Where(f => !(pa.Value.TryGetProperty(f, out var x) && pb.TryGetProperty(f, out var y) && x.GetRawText() == y.GetRawText()));
                        differences.Add("property " + codeName(pa.Value) + " (" + string.Join(", ", fields) + ")");
                    }
                    foreach (var pb in vb.EnumerateObject()) if (!va.TryGetProperty(pb.Name, out _)) differences.Add("property " + codeName(pb.Value) + " added");
                    continue;
                }
                differences.Add(name + (hasA && hasB ? "" : hasA ? " (missing after)" : " (added after)"));
            }
            return differences.Count == 0 ? "no visible difference" : string.Join(", ", differences.Take(12)) + (differences.Count > 12 ? ", ..." : "");
        } catch {
            return "different settings";
        }
    }
    static string codeName(JsonElement property) => property.TryGetProperty("CodeName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "?" : "?";
}
