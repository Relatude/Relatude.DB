using System.Text.Json;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.NodeServer;
using Relatude.DB.NodeServer.Json;
using Relatude.DB.NodeServer.Operations;
using Relatude.DB.Nodes;
using Relatude.DB.Transactions;

namespace Relatude.DB.Agents.App;

/// <summary>
/// Nodes written from JSON, in one transaction: all of it is written or none. A node made here can be named by a key of
/// the caller's ("@anna") wherever an id goes, before the insert that makes it too.
/// </summary>
sealed class NodeWriter(NodeStore store) {
    public const int MostActions = 500;
    static readonly QueryContext everything = QueryContext.AllContent;

    readonly Datamodel _dm = store.Datamodel;
    readonly Dictionary<string, Guid> _keys = new(StringComparer.Ordinal);
    readonly Dictionary<Guid, NodeTypeModel> _made = [];
    readonly TransactionData _transaction = new();
    // after every node is made, as a link or a reference may be to one made further down
    readonly List<Action> _after = [];
    // last, as an address is made unique among the nodes beside it, which the links say
    readonly Dictionary<Guid, string> _addresses = [];
    readonly List<Guid> _pages = []; // made with no address given: it follows the name
    readonly HashSet<Guid> _moved = [];

    public object Write(JsonElement arguments) {
        var actions = ToolJson.Items(arguments, "actions").ToArray();
        if (actions.Length == 0) throw refused("actions is a list of what to write. ");
        if (actions.Length > MostActions) throw refused("At most " + MostActions + " actions are written at once. ");
        for (var i = 0; i < actions.Length; i++) if (ToolJson.Text(actions[i], "do") == "insert") makeKey(actions[i], i);
        var written = new List<object>();
        for (var i = 0; i < actions.Length; i++) {
            try {
                written.Add(write(actions[i]));
            } catch (Exception e) when (e is not OperationCanceledException) {
                throw new OperationRefusedException((e as OperationRefusedException)?.Status ?? 400, "Nothing was written. Action " + (i + 1) + ": " + e.Message.Trim() + " ");
            }
        }
        foreach (var action in _after) action();
        foreach (var (id, address) in _addresses) _transaction.UpdateIfDifferentProperties(id, [NodeConstants.SystemAddressPropertyId], [address]);
        foreach (var id in _pages) _transaction.UpdateIfDifferentProperties(id, [NodeConstants.SystemAutoAddressPropertyId], [true]);
        if (_moved.Count > 0) _transaction.CheckAddresses(_moved);
        try {
            store.Execute(_transaction, flushToDisk: true); // an agent stops the application by killing it, often moments later
        } catch (Exception e) when (e is not OperationCanceledException) {
            throw new OperationRefusedException(400, "Nothing was written. " + messages(e));
        }
        var addressed = _addresses.Keys.Concat(_pages).Concat(_moved).Distinct().ToArray();
        return new { written, urls = addressed.Length == 0 ? null : addressed.ToDictionary(id => id, urlOf) };
    }

    // what the address came to: another where it was taken
    string? urlOf(Guid id) {
        try { return store.Datastore.GetUrl(new NodeKey(id), false, everything); } catch { return null; }
    }

    void setAddress(Guid id, JsonElement action) {
        if (ToolJson.Text(action, "address") is { Length: > 0 } address) _addresses[id] = address.Trim().Trim('/');
    }

    static string messages(Exception e) {
        var text = e.Message.Trim();
        for (var inner = e.InnerException; inner != null; inner = inner.InnerException) if (!text.Contains(inner.Message.Trim(), StringComparison.Ordinal)) text += " " + inner.Message.Trim();
        return text;
    }

    static OperationRefusedException refused(string message, int status = 400) => new(status, message);

    void makeKey(JsonElement action, int at) {
        if (ToolJson.Text(action, "key") is not { Length: > 0 } key) return;
        if (!key.StartsWith('@')) throw refused("Action " + (at + 1) + ": a key begins with @, as \"@" + key + "\". ");
        if (!_keys.TryAdd(key, given(action) ?? Guid.NewGuid())) throw refused("The key " + key + " is given to two nodes. ");
    }

    static Guid? given(JsonElement action) =>
        ToolJson.Text(action, "id") is not { Length: > 0 } text ? null : Guid.TryParse(text, out var id) && id != Guid.Empty ? id : throw refused("\"" + text + "\" is no id. ");

    object write(JsonElement action) => ToolJson.Text(action, "do") switch {
        "insert" => insert(action),
        "update" => update(action),
        "delete" => delete(action),
        "link" => link(action, add: true),
        "unlink" => link(action, add: false),
        var other => throw refused("do is insert, update, delete, link or unlink, not \"" + other + "\". "),
    };

    object insert(JsonElement action) {
        var type = madeAs(ModelView.TypeOf(_dm, ToolJson.Text(action, "type")));
        if (type.IsInnerNode) throw refused(type.CodeName + " lives inside other nodes, in an embedded property, and is not inserted on its own. ");
        if (type.IsAbstract) throw refused(type.CodeName + " is abstract: insert a type that inherits from it. ");
        var key = ToolJson.Text(action, "key");
        var id = key is { Length: > 0 } ? _keys[key] : given(action) ?? Guid.NewGuid();
        var values = new Properties<object>(type.AllProperties.Count);
        foreach (var (property, value) in given(type, action)) {
            if (property is RelationPropertyModel relation) setLinks(id, type, relation, value);
            else if (value.ValueKind == JsonValueKind.Null) continue;
            else if (namesLater(value)) writeAfter(id, property, value);
            else put(values, property, valueOf(property, value, new PropertyPath(id, property.Id)));
        }
        setAddress(id, action);
        if (!_addresses.ContainsKey(id) && PageAddresses.IsPage(type)) _pages.Add(id);
        fillDefaults(type, values);
        var now = DateTime.UtcNow;
        _transaction.InsertOrFail(new NodeData(id, 0, type.Id, now, now, values, null), null, null);
        _made[id] = type;
        return new { inserted = id, type = type.CodeName, key };
    }

    object update(JsonElement action) {
        var id = idOf(ToolJson.Text(action, "id"));
        var type = typeOf(id);
        var (properties, values) = (new List<Guid>(), new List<object>());
        foreach (var (property, value) in given(type, action)) {
            if (property is RelationPropertyModel relation) setLinks(id, type, relation, value);
            else if (value.ValueKind == JsonValueKind.Null) _transaction.ResetProperty(id, property.Id);
            else if (namesLater(value)) writeAfter(id, property, value);
            else {
                properties.Add(property.Id);
                values.Add(valueOf(property, value, new PropertyPath(id, property.Id)));
            }
        }
        if (properties.Count > 0) _transaction.UpdateIfDifferentProperties(id, [.. properties], [.. values]);
        setAddress(id, action);
        return new { updated = id, type = type.CodeName };
    }

    object delete(JsonElement action) {
        var id = idOf(ToolJson.Text(action, "id"));
        var type = typeOf(id);
        _transaction.DeleteOrFail(id);
        return new { deleted = id, type = type.CodeName };
    }

    object link(JsonElement action, bool add) {
        var id = idOf(ToolJson.Text(action, "id"));
        var type = typeOf(id);
        var property = propertyOf(type, ToolJson.Text(action, "property") ?? "");
        if (property is not RelationPropertyModel relation) throw refused(type.CodeName + "." + property.CodeName + " is no relation: write it as a value. ");
        var to = idsOf(ToolJson.Given(action, "to") ?? throw refused("to is the nodes to " + (add ? "link to" : "unlink") + ". "));
        foreach (var other in to) _after.Add(() => {
            var (source, target) = relation.FromTargetToSource ? (other, id) : (id, other);
            if (add) _transaction.SetRelation(relation.RelationId, source, target);
            else _transaction.ClearRelation(relation.RelationId, source, target);
            PageAddresses.AddMoved(store.Datastore, relation, id, other, _moved);
        });
        return add ? new { linked = id, property = relation.CodeName, to } : new { unlinked = id, property = relation.CodeName, to };
    }

    // a relation among the values: exactly the nodes given
    void setLinks(Guid id, NodeTypeModel type, RelationPropertyModel relation, JsonElement value) {
        var to = value.ValueKind == JsonValueKind.Null ? [] : idsOf(value);
        if (!relation.IsMany && to.Length > 1) throw refused(type.CodeName + "." + relation.CodeName + " takes one node. ");
        _after.Add(() => {
            if (!_made.ContainsKey(id)) {
                foreach (var other in store.Datastore.GetRelatedNodeIdsFromRelationId(relation.RelationId, id, relation.FromTargetToSource, everything)) PageAddresses.AddMoved(store.Datastore, relation, id, other, _moved);
                if (relation.FromTargetToSource) _transaction.ClearRelationsWithTarget(relation.RelationId, id);
                else _transaction.ClearRelationsWithSource(relation.RelationId, id);
            }
            foreach (var other in to) {
                _transaction.SetRelation(relation.RelationId, relation.FromTargetToSource ? other : id, relation.FromTargetToSource ? id : other);
                PageAddresses.AddMoved(store.Datastore, relation, id, other, _moved);
            }
        });
    }

    void writeAfter(Guid id, PropertyModel property, JsonElement value) {
        var written = valueOf(property, value, new PropertyPath(id, property.Id));
        _after.Add(() => _transaction.ForceUpdateProperties(id, [property.Id], [written]));
    }

    bool namesLater(JsonElement value) => value.ValueKind switch {
        JsonValueKind.String => value.GetString() is { } text && text.StartsWith('@') && _keys.TryGetValue(text, out var id) && !_made.ContainsKey(id),
        JsonValueKind.Array => value.EnumerateArray().Any(namesLater),
        JsonValueKind.Object => value.EnumerateObject().Any(m => namesLater(m.Value)),
        _ => false,
    };

    // ---------------------------------------------------------------- what is named

    Guid idOf(string? text) {
        if (string.IsNullOrWhiteSpace(text)) throw refused("id is the node's id, or the key of a node made in this call. ");
        if (text.StartsWith('@')) return _keys.TryGetValue(text, out var made) ? made : throw refused("No insert of this call has the key " + text + ". ");
        return Guid.TryParse(text, out var id) && id != Guid.Empty ? id : throw refused("\"" + text + "\" is no id. ");
    }

    Guid[] idsOf(JsonElement value) => [.. (value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1))
        .Select(v => v.ValueKind == JsonValueKind.String ? idOf(v.GetString()) : throw refused("\"" + v + "\" is no id. ")).Distinct()];

    NodeTypeModel typeOf(Guid id) {
        if (_made.TryGetValue(id, out var made)) return made;
        if (!store.Datastore.TryGet(id, out var node, everything)) throw refused("There is no node with the id " + id + ". ", 404);
        return _dm.NodeTypes.TryGetValue(node.NodeType, out var type) ? type : throw refused("The node " + id + " is of a type the datamodel does not have. ");
    }

    NodeTypeModel madeAs(NodeTypeModel type) => _dm.NodeTypes[_dm.ReplacementOf(type.Id)];

    static PropertyModel propertyOf(NodeTypeModel type, string name) {
        var property = type.AllProperties.Values.FirstOrDefault(p => !p.Internal && p.CodeName.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        return property ?? throw refused(type.CodeName + " has no property \"" + name + "\". It has " + string.Join(", ", type.AllProperties.Values.Where(p => !p.Internal).Select(p => p.CodeName).Order(StringComparer.Ordinal)) + ". ");
    }

    static IEnumerable<(PropertyModel Property, JsonElement Value)> given(NodeTypeModel type, JsonElement action) {
        if (ToolJson.Given(action, "values") is not { } values) yield break;
        if (values.ValueKind != JsonValueKind.Object) throw refused("values is an object: a value by each property's name. ");
        foreach (var value in values.EnumerateObject()) {
            var property = propertyOf(type, value.Name);
            if (NodeConstants.IsNodeDateProperty(property.Id)) throw refused(type.CodeName + "." + property.CodeName + " is set by the database. ");
            yield return (property, value.Value);
        }
    }

    // ---------------------------------------------------------------- values

    static void put(Properties<object> values, PropertyModel property, object value) {
        if (values.ContainsKey(property.Id)) throw refused(property.CodeName + " is given twice. ");
        values.Add(property.Id, value);
    }

    // the store fills in no defaults at an insert
    static void fillDefaults(NodeTypeModel type, Properties<object> values) {
        foreach (var p in type.AllProperties.Values) {
            if (p.Internal || values.ContainsKey(p.Id) || NodeConstants.IsNodeDateProperty(p.Id)) continue;
            if (p.PropertyType is PropertyType.Relation or PropertyType.Embedded or PropertyType.File) continue;
            if (type.GetDefaultValue(p) is { } value) values.Add(p.Id, value);
        }
    }

    object valueOf(PropertyModel property, JsonElement value, PropertyPath at) {
        switch (property) {
            case FilePropertyModel:
                throw refused(property.CodeName + " holds a file, which is uploaded in code or in the admin UI. ");
            case EmbeddedPropertyModel embedded:
                return innerNodes(embedded, value, at);
            case ReferencePropertyModel or GuidPropertyModel when value.ValueKind == JsonValueKind.String && value.GetString()!.StartsWith('@'):
                return idOf(value.GetString());
            case ReferencesPropertyModel:
                return idsOf(value);
            case IntegerPropertyModel { IsEnum: true } e when value.ValueKind == JsonValueKind.String:
                return enumValue(e.CodeName, value.GetString()!, e.LegalValueNames, e.LegalValues);
            case EnumArrayPropertyModel e when value.ValueKind == JsonValueKind.Array:
                return value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? enumValue(e.CodeName, v.GetString()!, e.LegalValueNames, e.LegalValues) : v.GetInt32()).ToArray();
            default:
                try {
                    return PropertyJson.Parse(property, value);
                } catch (Exception e) when (e is not OperationRefusedException) {
                    throw refused(e.Message);
                }
        }
    }

    // a [Flags] value is written as its names with commas between
    static int enumValue(string property, string text, string[]? names, int[]? values) {
        var found = 0;
        foreach (var name in text.Split(',', StringSplitOptions.TrimEntries)) {
            if (int.TryParse(name, out var number)) found |= number;
            else if (names != null && values != null && Array.FindIndex(names, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at && at < values.Length) found |= values[at];
            else throw refused("\"" + name + "\" is no value of " + property + (names == null ? ". " : ": it takes " + string.Join(", ", names) + ". "));
        }
        return found;
    }

    IInnerNodeDataMap innerNodes(EmbeddedPropertyModel embedded, JsonElement value, PropertyPath at) {
        embedded.GetKeyTypeOfPropertyIfPossible(_dm); // the map cannot be made before the type of its key is known
        var items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : value.ValueKind == JsonValueKind.Object ? [value] : throw refused(embedded.CodeName + " takes inner nodes: a list of objects, each with its values and \"$type\". ");
        var now = DateTime.UtcNow;
        var nodes = new List<NodeData>();
        foreach (var item in items) {
            if (item.ValueKind != JsonValueKind.Object) throw refused("An inner node of " + embedded.CodeName + " is an object. ");
            var type = innerType(embedded, ToolJson.Text(item, "$type"));
            var id = ToolJson.Text(item, "$id") is { Length: > 0 } text ? idOf(text) : Guid.NewGuid();
            var path = at.CreatePathToInnerNode(id);
            var values = new Properties<object>(type.AllProperties.Count);
            foreach (var member in item.EnumerateObject()) {
                if (member.Name is "$type" or "$id" || member.Value.ValueKind == JsonValueKind.Null) continue;
                var property = propertyOf(type, member.Name);
                if (property is RelationPropertyModel) throw refused(type.CodeName + "." + property.CodeName + " is a relation, which an inner node cannot have. ");
                put(values, property, valueOf(property, member.Value, new PropertyPath(path, property.Id)));
            }
            fillDefaults(type, values);
            nodes.Add(new NodeData(id, 0, type.Id, now, now, values, null));
        }
        var map = embedded.CreateInnerNodeDataMap(at, nodes);
        map.ValidateUniqueKeys();
        return map;
    }

    NodeTypeModel innerType(EmbeddedPropertyModel embedded, string? name) {
        bool takes(NodeTypeModel t) => !t.IsAbstract && embedded.IncludeTypes switch {
            IncludeTypeOptions.ThisTypeOnly => embedded.InnerNodeTypes.Contains(t.Id),
            IncludeTypeOptions.DescendingTypesOnly => !embedded.InnerNodeTypes.Contains(t.Id) && embedded.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
            _ => embedded.InnerNodeTypes.Any(t.ThisAndAllInheritedTypes.ContainsKey),
        };
        if (name != null) {
            var type = madeAs(ModelView.TypeOf(_dm, name));
            return takes(type) ? type : throw refused(embedded.CodeName + " takes no " + type.CodeName + ". ");
        }
        var all = _dm.NodeTypes.Values.Where(takes).ToArray();
        return all.Length == 1 ? madeAs(all[0]) : throw refused("An inner node of " + embedded.CodeName + " says its \"$type\": " + string.Join(", ", all.Select(t => t.CodeName).Take(30)) + ". ");
    }
}
