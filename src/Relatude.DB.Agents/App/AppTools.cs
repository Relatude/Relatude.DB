using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.NodeServer;
using Relatude.DB.NodeServer.Operations;
using Relatude.DB.Nodes;
using Relatude.DB.Query;

namespace Relatude.DB.Agents.App;

/// <summary>One call of an application's tool.</summary>
public sealed class AppToolContext : OperationContext {
    internal AppToolContext(Operation operation, JsonElement arguments, ToolCaller caller, HttpContext? http, CancellationToken cancellation) : base(arguments, cancellation, caller.UserId, operation) {
        Arguments = arguments;
        Http = http;
    }
    public JsonElement Arguments { get; }
    /// <summary>The request the call came with; null for one made in code.</summary>
    public HttpContext? Http { get; }
}

/// <summary>
/// The tools of an application on Relatude.DB for the agent that writes it. An application adds its own by registering
/// an operation of the domain <see cref="OperationDomains.App"/> with <see cref="OperationCallers.Agent"/> and
/// <see cref="Operation.Core"/>; its handler is given an <see cref="AppToolContext"/>.
/// </summary>
public sealed partial class AppTools : ToolSet {
    readonly IRelatudeDB _db;
    readonly RecentErrors _errors;
    readonly AgentsOptions _options;
    readonly IHostEnvironment _environment;

    public AppTools(OperationRegistry operations, IRelatudeDB db, RecentErrors errors, AgentsOptions options, IHostEnvironment environment) : base(operations, OperationDomains.App) {
        (_db, _errors, _options, _environment) = (db, errors, options, environment);
        register();
    }

    /// <summary>The server the database is one of; null where there is a store alone.</summary>
    internal Func<RelatudeDBServer?> Server { get; init; } = () => RelatudeDBRuntime.IsInitialized ? RelatudeDBRuntime.Server : null;

    NodeStoreContainer? container => Server()?.DefaultContainer;

    public async Task<JsonElement> CallAsync(string name, JsonElement? arguments, ToolCaller caller, HttpContext? http = null, CancellationToken cancellation = default) {
        var (tool, given) = Find(name, arguments, caller);
        object? result;
        try {
            result = await tool.Handler(new AppToolContext(tool, given, caller, http, cancellation));
        } catch (Exception e) when (e is not (OperationRefusedException or OperationCanceledException)) {
            throw new OperationRefusedException(500, e.GetType().Name + ": " + said(e));
        }
        return Answer(name, result, caller);
    }

    static string said(Exception e) {
        var text = e.Message.Trim();
        for (var inner = e.InnerException; inner != null; inner = inner.InnerException) if (!text.Contains(inner.Message.Trim(), StringComparison.Ordinal)) text += " " + inner.Message.Trim();
        return text;
    }

    const string readAs = """
        "as": { "type": "string", "description": "Who reads: admin (everything, unless said), anonymous, or a user's id. Read as a visitor to see what read access leaves out." },
        "culture": { "type": "string", "description": "The language to read in, by its code: en-US." }
        """;

    void register() {
        void add(string name, string title, string description, string schema, Func<AppToolContext, Task<object?>> handler, bool readOnly = true) => Operations.Register(new Operation {
            Domain = OperationDomains.App, Name = name, Title = title, Description = description, InputSchema = ToolJson.Schema(schema),
            Callers = [OperationCallers.Agent], Core = true, ReadOnly = readOnly, Destructive = !readOnly, Handler = ctx => handler((AppToolContext)ctx),
        });

        add("app_overview", "Look at the application", "The application as it runs: its addresses, whether its database is open (and if not, why), its node types with how many nodes each has, its languages, its last errors and the guides there are. Call it first.",
            """{ "type": "object", "properties": {}, "additionalProperties": false }""", overview);

        add("model_describe", "Describe the datamodel", "The datamodel the database is running with: each node type with its properties, indexes and rules, and the relations. Without types, all of the application's own, and the names of those its libraries bring. Ask again after the C# model was changed and the application started again, to see what came of it.",
            """
            { "type": "object", "properties": {
                "types": { "type": "array", "items": { "type": "string" }, "description": "Node types by name; each is then shown with the properties it inherits." },
                "native": { "type": "boolean", "description": "true has the database's own types too: users, groups, collections, languages." },
                "ids": { "type": "boolean", "description": "true has the ids of types, properties and relations." }
              }, "additionalProperties": false }
            """,
            async ctx => ModelView.Describe((await open(ctx.Cancellation)).Datamodel, [.. ToolJson.Items(ctx.Arguments, "types").Select(t => t.ToString())], ToolJson.Flag(ctx.Arguments, "native"), ToolJson.Flag(ctx.Arguments, "ids")));

        add("query", "Run a query", "Runs a query and answers its result. A query is text: a node type and the methods of the C# query API on it, as Product.Where(p => p.Price > 100 && p.Name.Contains(\"sofa\")).OrderBy(p => p.Price).Page(0, 20), or .Include(p => p.Category), .WhereSearch(\"red sofa\"), .Count(), .Facets(), .Select(p => new { p.Name }). Name a page size: an answer too long is refused. The guide relatude-db/queries has every method.",
            """
            { "type": "object", "properties": {
                "query": { "type": "string" },
                "parameters": { "type": "object", "description": "Values for names used in the query, as { \"min\": 100 } for p.Price > min." },
            """ + readAs + """
              }, "required": ["query"], "additionalProperties": false }
            """, query);

        add("node_get", "Read a node", "One node by its id: its type, every value, its access, and the nodes it is related to.",
            """
            { "type": "object", "properties": {
                "id": { "type": "string" },
                "related": { "type": "integer", "description": "How many nodes of each relation are named: 10 unless said, 200 at most." },
            """ + readAs + """
              }, "required": ["id"], "additionalProperties": false }
            """, get);

        add("node_write", "Write nodes", "Writes to the database in one transaction: all of it or nothing. For test data and for looking into a problem; data every installation needs belongs in the application's code. It writes as the administrator, so no access rule stops it.",
            """
            { "type": "object", "properties": {
                "actions": { "type": "array", "minItems": 1, "maxItems": 500, "items": { "type": "object", "properties": {
                    "do": { "type": "string", "enum": ["insert", "update", "delete", "link", "unlink"] },
                    "type": { "type": "string", "description": "insert: the node type." },
                    "key": { "type": "string", "description": "insert: a name for the new node in this call, as @anna, to give wherever an id goes." },
                    "id": { "type": "string", "description": "The node's id or key. For an insert, an id of your own choosing; left out, it gets a new one." },
                    "values": { "type": "object", "description": "insert and update: values by property name. null resets one. A relation or reference takes an id or a key, or a list of them, and a relation is then set to exactly those. An embedded property takes its inner nodes, each an object with its values and $type. An enum takes its name." },
                    "address": { "type": "string", "description": "insert and update: the node's own part of its URL, as spring-trips. A page made without one gets one that follows its name, and one that is taken where the page is gets a number: urls in the answer says what each came to. A page also needs its Parent, among its values." },
                    "property": { "type": "string", "description": "link and unlink: the relation property of the node." },
                    "to": { "type": "array", "items": { "type": "string" }, "description": "link and unlink: the other nodes, by id or key." }
                  }, "required": ["do"], "additionalProperties": false } }
              }, "required": ["actions"], "additionalProperties": false }
            """,
            async ctx => new NodeWriter(await open(ctx.Cancellation)).Write(ctx.Arguments), readOnly: false);

        add("logs", "Read the logs", "The database's own logs (system, query, transaction, task and more) and the application's. Without a log's key, the logs there are, with their columns. With one, its entries, the newest first, of the last 24 hours unless a range is given; with statistics, what it keeps count of instead.",
            """
            { "type": "object", "properties": {
                "log": { "type": "string", "description": "The log's key." },
                "statistics": { "type": "boolean", "description": "true answers a statistic in place of entries." },
            """ + LogReader.RangeSchema + """
                "search": { "type": "string", "description": "Words every entry must hold: timeout, \"a phrase\", -not, time*out, column:value." },
                "skip": { "type": "integer" },
                "take": { "type": "integer", "description": "30 unless said, 1000 at most." },
                "chars": { "type": "integer", "description": "What a text is cut to: 500 unless said." },
                "oldestFirst": { "type": "boolean" },
                "property": { "type": "string", "description": "Of statistics: a column's key; left out, the entries are counted." },
                "statistic": { "type": "string", "description": "Of statistics: which one, where the column keeps several." },
                "interval": { "type": "string", "enum": ["minute", "hour", "day", "week", "month"], "description": "Of statistics: how long each point is." },
                "points": { "type": "boolean", "description": "Of statistics: false leaves the points out." }
              }, "additionalProperties": false }
            """, logs);

        add("errors_recent", "Read the last errors", "The exceptions and errors the application has logged since it started, the last first, each with where it was thrown and the address asked for; and why the database did not open, when it did not.",
            """
            { "type": "object", "properties": {
                "take": { "type": "integer", "description": "10 unless said, 50 at most." },
                "warnings": { "type": "boolean", "description": "true has the warnings too, and those the database itself has written in its log." },
                "search": { "type": "string", "description": "Text the error holds." }
              }, "additionalProperties": false }
            """, errors);

        add("guide", "Read the guides", "How to build on Relatude.DB: models, relations, queries, writing, files, configuration, pitfalls, and websites on Relatude.DB.Web. Without arguments, the guides there are. With search, the sections that hold the words.",
            """
            { "type": "object", "properties": {
                "topic": { "type": "string", "description": "A guide, as relatude-db/queries." },
                "section": { "type": "string", "description": "The heading of a section of it." },
                "search": { "type": "string" }
              }, "additionalProperties": false }
            """,
            ctx => Task.FromResult<object?>(
                ToolJson.Text(ctx.Arguments, "topic") is { Length: > 0 } topic ? Guides.Read(topic, ToolJson.Text(ctx.Arguments, "section"))
                : ToolJson.Text(ctx.Arguments, "search") is { Length: > 0 } search ? Guides.Search(search)
                : Guides.List()));
    }

    // ---------------------------------------------------------------- the database

    /// <summary>The database as the administrator; waited for while it opens, and refused with the reason when it will not.</summary>
    async Task<NodeStore> open(CancellationToken cancellation) {
        var until = Environment.TickCount64 + (long)_options.WaitForDatabase.TotalMilliseconds;
        while (!_db.IsOpen) {
            var at = container;
            if (at is { IsOpening: false, StartUpException: { } failure }) throw new OperationRefusedException(503, "The database did not open: " + said(failure) + " errors_recent says where. ");
            if (Environment.TickCount64 >= until) throw new OperationRefusedException(503, at is { IsOpening: true } ? "The database is still opening. Try again in a moment. " : "The database is not open. ");
            await Task.Delay(100, cancellation);
        }
        return _db.AdminDB;
    }

    async Task<NodeStore> openAs(AppToolContext ctx) {
        var admin = await open(ctx.Cancellation);
        var culture = ToolJson.Text(ctx.Arguments, "culture") is { Length: > 0 } code ? code.Trim() : null;
        switch (ToolJson.Text(ctx.Arguments, "as")?.Trim().ToLowerInvariant()) {
            case null or "" or "admin": return culture == null ? admin : admin.Context.Culture(culture).Create();
            case "anonymous": return _db.AsAnonymous(culture);
            case var id:
                if (!Guid.TryParse(id, out var user)) throw new OperationRefusedException(400, "as is admin, anonymous or a user's id. ");
                if (!admin.Datastore.Exists(user, QueryContext.AllContent)) throw new OperationRefusedException(404, "There is no user with the id " + id + ". ");
                return _db.AsUser(user, culture);
        }
    }

    // ---------------------------------------------------------------- queries

    async Task<object?> query(AppToolContext ctx) {
        var text = ToolJson.Text(ctx.Arguments, "query")?.Trim();
        if (string.IsNullOrEmpty(text)) throw new OperationRefusedException(400, "query is the query's text, as Product.Where(p => p.Price > 100).Page(0, 20). ");
        var store = await openAs(ctx);
        var parameters = ToolJson.Given(ctx.Arguments, "parameters") is { ValueKind: JsonValueKind.Object } given
            ? given.EnumerateObject().Select(p => new Parameter(p.Name, value(p.Value))).ToList() : [];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation);
        limit.CancelAfter(_options.QueryTimeout);
        try {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            return await Task.Run(async () => {
                var result = await store.EvaluateForJsonAsync(text, parameters, store.QueryContext.WithCancellation(limit.Token));
                // read as it is written, so an answer too long is stopped on the way
                var json = ValueJson.Write(result, MaxResultChars, limit.Token) ?? throw new OperationRefusedException(413, "The result is more than the " + MaxResultChars + " characters a tool may answer. Ask for less: .Page(0, 20), .Count(), or .Select(x => new { x.Name }). ");
                return (object?)new { ms = Math.Round(watch.Elapsed.TotalMilliseconds, 1), result = json, note = textSearch().IsMatch(text) && isEmpty(json) ? passedBy(store, text) : null };
            }, limit.Token);
        } catch (OperationCanceledException) when (!ctx.Cancellation.IsCancellationRequested) {
            throw new OperationRefusedException(408, "The query took more than " + _options.QueryTimeout.TotalSeconds + " seconds and was stopped. ");
        } catch (Exception e) when (e is not (OperationRefusedException or OperationCanceledException)) {
            var type = typeOf(text);
            var known = store.Datamodel.NodeTypesByShortName.ContainsKey(type) || text.StartsWith("Relatude.", StringComparison.Ordinal) ? "" : " \"" + type + "\" is not a node type of this datamodel. " + ModelView.Known(store.Datamodel);
            throw new OperationRefusedException(400, said(e) + known);
        }
    }

    [GeneratedRegex(@"\.\s*(Where)?Search\s*\(")]
    private static partial Regex textSearch();
    static bool isEmpty(JsonElement result) => result.ValueKind switch {
        JsonValueKind.Array => result.GetArrayLength() == 0,
        JsonValueKind.Number => result.TryGetInt64(out var count) && count == 0,
        JsonValueKind.Object => result.TryGetProperty("totalCount", out var total) && isEmpty(total),
        _ => false,
    };
    static string? passedBy(NodeStore store, string text) {
        if (!store.Datamodel.NodeTypesByShortName.TryGetValue(typeOf(text), out var types)) return null;
        return TextSearchReach.Why([.. types.SelectMany(type => TextSearchReach.PassedBy(type, t => store.QueryType(t.Id).Count() > 0)).Distinct()]);
    }
    static string typeOf(string query) => new([.. query.TakeWhile(c => char.IsLetterOrDigit(c) || c is '_')]); // a query begins with its type's name

    static object? value(JsonElement e) => e.ValueKind switch {
        JsonValueKind.String when e.TryGetGuid(out var id) => id,
        JsonValueKind.String when e.TryGetDateTime(out var moment) => moment.ToUniversalTime(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number when e.TryGetInt32(out var i) => i,
        JsonValueKind.Number when e.TryGetInt64(out var l) => l,
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => throw new OperationRefusedException(400, "A parameter is a text, a number, true or false. "),
    };

    // ---------------------------------------------------------------- one node

    async Task<object?> get(AppToolContext ctx) {
        if (!Guid.TryParse(ToolJson.Text(ctx.Arguments, "id"), out var id)) throw new OperationRefusedException(400, "id is the node's id. ");
        var store = await openAs(ctx);
        var (data, dm) = (store.Datastore, store.Datamodel);
        var qx = store.QueryContext;
        var hidden = false;
        if (!data.TryGet(id, out var node, qx)) {
            if (!data.TryGet(id, out node, QueryContext.AllContent)) throw new OperationRefusedException(404, "There is no node with the id " + id + ". ");
            if (ToolJson.Text(ctx.Arguments, "as") is { } reader and not ("" or "admin")) throw new OperationRefusedException(403, "There is a node with this id, but " + reader + " cannot read it: it is not published, or its read access is for others. ");
            (hidden, qx) = (true, QueryContext.AllContent);
        }
        var take = Math.Clamp(ToolJson.Number(ctx.Arguments, "related") ?? 10, 0, 200);
        var type = dm.NodeTypes[node.NodeType];
        var meta = node.Meta;
        return new {
            id, type = type.FullName, name = NodeName.Of(node), created = node.CreatedUtc, changed = node.ChangedUtc,
            note = hidden ? "An ordinary read does not find this node: it has no published version, or is of a hidden type. " : null,
            url = url(),
            access = meta == null ? null : new { read = group(meta.ReadAccess), editView = group(meta.EditViewAccess), edit = group(meta.EditAccess), publish = group(meta.PublishAccess), collection = group(meta.CollectionId) },
            values = ValueJson.Write(store.Mapper.CreateObjectFromNodeData(node, null, store), MaxResultChars, ctx.Cancellation) ?? throw new OperationRefusedException(413, "The node's values are more than a tool may answer. Ask for some of them: " + type.CodeName + ".Where(x => x.Id == \"" + id + "\").Select(x => new { x.Id }). "),
            related = type.AllProperties.Values.OfType<RelationPropertyModel>().Where(p => !p.Internal).OrderBy(p => p.CodeName, StringComparer.Ordinal).Select(p => (p.CodeName, Ids: data.GetRelatedNodeIdsFromRelationId(p.RelationId, id, p.FromTargetToSource, qx).ToArray())).Where(r => r.Ids.Length > 0)
                .ToDictionary(r => r.CodeName, r => new { count = r.Ids.Length, nodes = r.Ids.Take(take).Select(named) }),
        };

        string? url() {
            try { return data.GetUrl(new NodeKey(id), false, qx) is { Length: > 0 } found ? found : null; } catch { return null; } // not every node has one
        }
        static Guid? group(Guid of) => of == Guid.Empty ? null : of;
        object named(Guid other) => data.TryGet(other, out var n, qx) ? new { id = other, type = dm.NodeTypes.TryGetValue(n.NodeType, out var t) ? t.CodeName : null, name = NodeName.Of(n) } : new { id = other, type = (string?)null, name = (string?)null };
    }
}
