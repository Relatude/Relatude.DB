using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.FileConversion;
using Relatude.DB.NodeServer.Json;
using Relatude.DB.Nodes;
using Relatude.DB.Query;
using Relatude.DB.Query.Data;
using Relatude.DB.Web;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The query section of the admin UI: search a node type, narrow it with facets, open a hit and edit it.
///
/// Two things are worth knowing about how this talks to the store.
///
/// Facets are automatic. A facet query with no AddFacet call lets the engine pick the facetable
/// properties of whatever the result set holds (Definition.GetFacetPropertiesForSet), which is the
/// authoritative answer and covers types this page knows nothing about. The engine leaves out the
/// properties with too many distinct values to facet on, but the ones it keeps can still hold more
/// buckets than a rail can show, so they are trimmed here, after counting - never by asking the
/// engine for fewer, which would turn the automatic selection off (SetFacetOptions implies AddFacet).
///
/// Nothing here goes through the object mapper. The query string is built with the typed query API
/// but executed against the datastore directly, so hits and facet buckets arrive as node data. A
/// database whose model exists only as json has no compiled classes to map to, and this page has to
/// work there too.
/// </summary>
sealed partial class UIQuery {
    // what a facet rail can show before it becomes a scroll of its own; "show all" raises it per facet
    const int maxFacetValues = 24;
    const int maxFacetValuesExpanded = 500;
    const int maxSummaryValues = 4;
    const int summaryValueLength = 160;
    // the snippet under a hit: long enough to carry the words around the match, short enough to stay
    // two lines. maxSampledProperties bounds the search for it - a wide type holding long texts must
    // not turn one page of hits into a scan of everything it has
    const int snippetLength = 220;
    const int maxSampledProperties = 20;
    const int maxLookupResults = 50;
    // the nodes of a type whose names are read to find one by any part of its name; of more, the index of names answers
    const int maxNamesRead = 1000;
    const int maxPathLevels = 8;
    const int maxInnerNodesShown = 20;
    // What one page of hits may hold. Large pages are asked for on purpose - the page size list goes
    // up to a hundred thousand, and "all" means this - but every row is a node read, and a row of the
    // table view is a read per cell, so the ceiling stays: past it the page would be building a scan
    // of the whole store on the request thread. A result larger than one page is still paged through.
    const int maxPageSize = 100_000;
    const int maxTableColumns = 50;
    const int maxTableCellLength = 300;
    const int maxReferencesInCell = 5;
    internal const int maxCsvRows = 1_000_000;
    const int maxPreviewSize = 4000; // the largest image the media route will render, per side

    readonly RelatudeDBServer _server;
    internal UIQuery(RelatudeDBServer server) => _server = server;

    internal void Register(UICommands commands) {
        commands.Register("query.model", ctx => model(ctx.Payload<StorePayload>().StoreId));
        commands.Register("query.wait", ctx => wait(ctx.Payload<StorePayload>().StoreId));
        commands.Register("query.search", async ctx => await search(ctx.Payload<SearchPayload>(), ctx.Cancellation));
        commands.Register("query.node", ctx => node(ctx.Payload<NodePayload>()));
        commands.Register("query.nodes", ctx => nodes(ctx.Payload<NodesPayload>()));
        commands.Register("query.save", async ctx => await save(ctx.Payload<SavePayload>()));
        commands.Register("query.saveMany", async ctx => await saveMany(ctx.Payload<SaveManyPayload>()));
        commands.Register("query.create", async ctx => await create(ctx.Payload<CreatePayload>()));
        commands.Register("query.delete", async ctx => await delete_(ctx.Payload<NodePayload>()));
        commands.Register("query.deleteMany", async ctx => await deleteMany(ctx.Payload<NodesPayload>()));
        commands.Register("query.saveEmbedded", async ctx => await saveEmbedded(ctx.Payload<SaveEmbeddedPayload>()));
        commands.Register("query.nodeMeta", ctx => nodeMeta(ctx.Payload<NodePayload>()));
        commands.Register("query.saveMeta", ctx => saveMeta(ctx.Payload<SaveMetaPayload>()));
        commands.Register("query.nodeVersions", ctx => nodeVersions(ctx.Payload<VersionsPayload>()));
        commands.Register("query.lookup", ctx => lookup(ctx.Payload<LookupPayload>()));
        commands.Register("query.refs", ctx => refs(ctx.Payload<NodesPayload>()));
        commands.Register("query.pivotModel", ctx => pivotModel(ctx.Payload<PivotModelPayload>()));
        commands.Register("query.pivot", async ctx => await pivot(ctx.Payload<PivotPayload>(), ctx.Cancellation));
        commands.Register("query.groupBy", async ctx => await groupBy(ctx.Payload<GroupByPayload>(), ctx.Cancellation));
        commands.Register("query.visual", async ctx => await visual(ctx.Payload<VisualPayload>(), ctx.Cancellation));
        commands.Register("query.map", async ctx => await map(ctx.Payload<MapPayload>(), ctx.Cancellation));
        commands.Register("query.cloud", async ctx => await cloud(ctx.Payload<CloudPayload>(), ctx.Cancellation));
        commands.Register("query.nodeId", ctx => nodeGuid(ctx.Payload<NodeIntPayload>()));
        commands.Register("query.nodeIds", ctx => nodeGuids(ctx.Payload<NodeIntsPayload>()));
        commands.Register("query.selectAll", async ctx => await selectAll(ctx.Payload<SearchPayload>(), ctx.Cancellation));
        commands.Register("query.common", async ctx => await common(ctx.Payload<CommonPayload>(), ctx.Cancellation));
        commands.Register("query.saveAll", async ctx => await saveAll(ctx.Payload<SaveAllPayload>()));
        commands.Register("query.deleteAll", async ctx => await deleteAll(ctx.Payload<SearchPayload>()));
        commands.Register("query.cards", ctx => cards(ctx.Payload<CardsPayload>()));
        commands.Register("query.columns", ctx => columnsOf(ctx.Payload<ColumnsPayload>()));
        commands.Register("query.fileTarget", ctx => fileTarget(ctx.Payload<FileTargetPayload>()));
        commands.Register("query.fileCommit", async ctx => await fileCommit(ctx.Payload<FileCommitPayload>()));
        commands.Register("query.fileClear", async ctx => await fileClear(ctx.Payload<FileClearPayload>()));
        commands.Register("query.restoreVersion", async ctx => await restoreVersion(ctx.Payload<RestoreVersionPayload>()));
        commands.Register("query.revisions", ctx => revisions(ctx.Payload<RevisionsPayload>()));
        commands.Register("query.revisionAction", async ctx => await revisionAction(ctx.Payload<RevisionActionPayload>()));
        commands.Register("query.addCulture", ctx => addCulture(ctx.Payload<AddCulturePayload>()));
    }

    // Reading and writing as an administrator: hidden and unpublished nodes are part of what this
    // page is for. Deleted ones are not - they are not editable and would only be confusing here.
    static readonly QueryContext adminContext = QueryContext.AllContent;
    // the same, for a query the page can stop: its Stop button, a newer query taking over, or the request
    // given up on all cancel the token (see UICommandContext.Cancellation), and the store stops at its next check
    static QueryContext readContext(CancellationToken cancel) => cancel.CanBeCanceled ? adminContext.WithCancellation(cancel) : adminContext;

    NodeStore store(Guid storeId) {
        if (!_server.Containers.TryGetValue(storeId, out var c)) throw new Exception("Database not found. ");
        if (c.Store == null || c.Store.State != DataStoreState.Open) throw new Exception("The database is not open. ");
        return c.Store;
    }
    Settings.NodeStoreContainerSettings? settingsOf(Guid storeId) => _server.Containers.TryGetValue(storeId, out var c) ? c.Settings : null;

    // ---- the model behind the page: what can be queried, and which search options mean anything ----

    object model(Guid storeId) {
        var s = store(storeId);
        var dm = s.Datastore.Datamodel;
        // A type is worth listing when it can be queried at all. Inner node types cannot: they exist
        // only inside an embedded property of another node and have no id set of their own.
        var listed = dm.NodeTypes.Values
            .Where(t => !t.IsInnerNode)
            // the base type is every node at once rather than a type anyone named, so it heads the
            // list instead of sorting under I for INode
            .OrderBy(t => t.Id == NodeConstants.BaseNodeTypeId ? 0 : 1)
            .ThenBy(t => t.CodeName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        // null for a type not counted because a transaction held the store: the page shows it as
        // unknown and asks again, rather than waiting for the transaction with nothing on screen.
        // A type the engine cannot count is 0, as it always was
        var counts = UITypeCounts.Count(s, listed.Select(t => t.Id), adminContext, out var complete);
        var types = listed
            .Select(t => (object)new {
                t.Id,
                Name = t.CodeName,
                t.FullName,
                t.IsInterface,
                t.Hidden,
                IsBase = t.Id == NodeConstants.BaseNodeTypeId,
                // the type picker marks a type the way the model editor does: its kind by icon shape,
                // the source it came from by colour
                Kind = t.ModelType.ToString(),
                // the icon it is shown with, its own or the closest base type's: a name of the icon
                // library or SVG source, which the page draws (see IconLibrary)
                Icon = dm.GetIcon(t),
                SourceId = t.DatamodelSourceId,
                // whether "New node" can make one: the base type stands for all types at once, no node is of an
                // abstract type, and a type the model knows but no loaded assembly implements has nothing to instantiate
                CanCreate = t.Id != NodeConstants.BaseNodeTypeId && !t.IsAbstract && findClrType(s, t) != null,
                Count = counts.TryGetValue(t.Id, out var n) ? n : complete ? 0 : (long?)null,
            })
            .ToArray();
        // The semantic half of the search only exists when there is an AI provider to embed the query
        // with AND something indexed by it; without both, the two sliders would change nothing.
        var ai = aiSettings(s);
        var semantic = dm.Properties.Values.Any(p => p is StringPropertyModel sp && sp.IndexedBySemantic && !sp.Internal)
            || dm.NodeTypes.Values.Any(t => t.SemanticIndex == true);
        return new {
            StoreId = storeId,
            Types = types,
            Sources = UIModelInfo.Sources(dm, settingsOf(storeId)),
            BaseTypeId = NodeConstants.BaseNodeTypeId,
            HasAi = ai != null,
            HasSemanticIndex = semantic,
            // what the engine uses when the query leaves them out, so the sliders start where the
            // database itself starts (see NodeCollectionData.ResolveSearchSettings)
            DefaultSemanticRatio = ai?.DefaultSemanticRatio ?? 0.5,
            DefaultMinimumSimilarity = ai?.DefaultMinimumSimilarity ?? 0.34,
        };
    }
    static AI.AIProviderSettings? aiSettings(NodeStore s) {
        if (!s.Datastore.HasAIEngine) return null;
        return s.Datastore.AI.Settings;
    }

    // ---- what a slow query is waiting for ----

    /// <summary>
    /// Why a query on the page may be taking its time: queries wait for the store lock while a writer
    /// holds it - a transaction for as long as it runs - and this says how many are waiting and what the
    /// store is busy with. Read without the lock, so it answers while they wait.
    /// </summary>
    object wait(Guid storeId) {
        var status = store(storeId).Datastore.GetStatus();
        var busy = new List<object>();
        void collect(IEnumerable<ActivityBranch> branches) {
            foreach (var b in branches) {
                // what holds or wants the write lock, not the queries and reads lined up behind it
                if (b.Activity.Category is not (DataStoreActivityCategory.Querying or DataStoreActivityCategory.RunningTask or DataStoreActivityCategory.IndexWarmup)) {
                    busy.Add(new { Category = b.Activity.Category.ToString(), b.Activity.Description, Progress = b.Activity.PercentageProgress });
                }
                collect(b.Children);
            }
        }
        collect(status.ActivityTree);
        return new { status.ReadersWaiting, status.WritersWaiting, Busy = busy };
    }

    // ---- the search itself ----

    async Task<object> search(SearchPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        var pageSize = Math.Clamp(p.PageSize <= 0 ? 25 : p.PageSize, 1, maxPageSize);
        var pageIndex = Math.Max(0, p.Page);
        // Reading the page is a node read per row - a hundred thousand of them on a page set to
        // "All" - and a summary view draws none of them. So it is asked for as the smallest page
        // there is: the total and the facets are counted over the whole result either way, and the
        // one node that page holds is never read (the hits are not built below).
        var queryString = queryFor(s, dm, p, typeId, p.Summary ? 0 : pageIndex, p.Summary ? 1 : pageSize);

        var sw = Stopwatch.StartNew();
        // executed on the datastore rather than through the facet query object, so hits and buckets
        // stay as node data instead of being mapped to model classes that may not exist
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        sw.Stop();
        // a query with no facet clause answers as a plain collection: same hits, no buckets
        var result = data as FacetQueryResultData;
        var nodes = result?.Result ?? data as IStoreNodeDataCollection
            ?? throw new Exception("The query did not return a collection of nodes. ");

        var expanded = new HashSet<Guid>(p.Expanded ?? []);
        var facets = result == null || !p.Facets ? [] : result.Facets.Values
            .Select(f => facetView(dm, f, expanded.Contains(f.PropertyId)))
            .Where(f => f != null)
            .OrderBy(f => f!.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        // the table needs a value per column for every row, which is a node read per cell; the list
        // needs a handful of values per row. Only one of them is built.
        var columns = columnsFor(dm, nodeType, p);
        var terms = termsOf(string.IsNullOrWhiteSpace(p.Text) ? p.Text : applyMatch(p.Text, p.Match));
        object[] hits = p.Summary ? [] : [.. nodes.NodeValues
            .Select(n => columns == null ? hitView(dm, n, terms) : hitView(dm, n, terms, s, columns, maxTableCellLength, p.Edit))];
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            Total = nodes.TotalCount,
            SourceCount = result?.SourceCount ?? nodes.TotalCount, // nothing was filtered out without facets
            Page = pageIndex,
            PageSize = pageSize,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Query = queryString,
            Facets = facets,
            Columns = columns?.Select(c => (object)new {
                c.Key,
                c.Name,
                Type = c.TypeName,
                c.Sortable,
                // what a cell of this column is edited with, when it can be edited at all
                Editor = cellEditor(c.Property),
                Options = c.Property is IntegerPropertyModel ic ? choices(ic.LegalValues, ic.LegalValueNames) : null,
                Choices = c.Property is StringPropertyModel sc ? sc.LegalValues : null,
            }).ToArray(),
            // false when a sort was asked for and could not be given, so the page never claims an order it has not got
            SortApplied = string.IsNullOrEmpty(p.SortBy) || queryString.Contains(".OrderBy(", StringComparison.Ordinal),
            Hits = hits,
        };
    }

    internal static Guid queriedType(Datamodel dm, Guid? given)
        => given is Guid id && dm.NodeTypes.ContainsKey(id) ? id : NodeConstants.BaseNodeTypeId;

    // Every word the page splits the search text into, marked with the operator the chosen match
    // asks for. WILDCARD, the default and what the box has always done, appends a trailing star:
    // the search runs on every keystroke, so the word being typed is almost always half a word, and
    // a term the index has to match whole would find nothing until the moment it is finished -
    // TermSet.Parse reads the trailing star as a prefix term, which is what makes "cor" find "cork".
    // FUZZY appends a tilde instead, so a word may be misspelled by an edit or two. EXACT marks
    // nothing: the word has to be in the text as written.
    //
    // A word already carrying a wildcard or a fuzzy marker is left exactly as written, whatever the
    // setting says: someone who types their own search syntax means it. The wildcard stays out of
    // the separator set for the same reason - splitting on it would hide the very character being
    // looked for. Only the word index sees any of this; the semantic half is given the plain words
    // (SearchUtil.StripOperators).
    internal const string matchWildcard = "wildcard";
    internal const string matchFuzzy = "fuzzy";
    internal const string matchExact = "exact";
    static readonly char[] searchWordSeparators = [.. SearchConst.DIVIDERS.Where(c => c != SearchConst.WILDCARD)];
    static string applyMatch(string text, string? match) {
        if (string.Equals(match, matchExact, StringComparison.OrdinalIgnoreCase)) return text;
        var marker = string.Equals(match, matchFuzzy, StringComparison.OrdinalIgnoreCase) ? SearchConst.FUZZY : SearchConst.WILDCARD;
        var words = text.Split(searchWordSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return text;
        return string.Join(' ', words.Select(w =>
            w.Contains(SearchConst.WILDCARD) || w.Contains(SearchConst.FUZZY) ? w : w + marker));
    }

    /// <summary>
    /// The query string behind the page: the type, the free text search, and the facet selection.
    ///
    /// The facet clause is left off entirely when the page is neither showing facets nor filtering
    /// by one. Counting buckets is the expensive half of this query - every facetable property of
    /// the result set, every page - and asking for it when nothing will read it is the difference
    /// between browsing a large store and waiting for it.
    /// </summary>
    internal static string queryFor(NodeStore s, Datamodel dm, SearchPayload p, Guid typeId, int pageIndex, int pageSize) {
        var q = s.QueryType(typeId, adminContext);
        if (!string.IsNullOrWhiteSpace(p.Text)) {
            q = q.WhereSearch(applyMatch(p.Text, p.Match), p.SemanticRatio, (float?)p.MinimumSimilarity, p.AnyWord);
        }
        var selections = (p.Selections ?? []).Where(s => dm.Properties.ContainsKey(s.PropertyId) && s.Values?.Length > 0).ToArray();
        var order = selections.Length == 0 ? orderClause(dm, p.SortBy, p.SortDescending) : "";
        if (!p.Facets && selections.Length == 0) return paged(q, pageIndex, pageSize, order);
        var fq = q.Facets();
        if (p.PropertyScope == "type") fq = fq.AddFacetsOfType(typeId);
        foreach (var selection in selections) {
            foreach (var value in selection.Values!) {
                if (value.Value == null) fq = fq.SetFacetMissingValue(selection.PropertyId);
                else if (value.Value2 == null) fq = fq.SetFacetValue(selection.PropertyId, value.Value);
                else fq = fq.SetFacetRangeValue(selection.PropertyId, value.Value, value.Value2);
            }
        }
        var withFacets = fq.Page(pageIndex, pageSize).ToString();
        if (order.Length == 0) return withFacets;
        // The ordering has to go on the node query, before the facet clauses, and the facet query
        // has no way to take it: it renders as the node query's own string followed by its clauses.
        // So it is spliced in at that seam, which the check below makes sure is where it looks.
        var baseQuery = q.ToString();
        if (baseQuery == null || !withFacets.StartsWith(baseQuery, StringComparison.Ordinal)) return withFacets;
        return baseQuery + order + withFacets[baseQuery.Length..];
    }

    /// <summary>
    /// An OrderBy clause for the column the table is sorted by, or nothing.
    ///
    /// It is dropped as soon as a facet is selected: filtering by one is a set intersection, and the
    /// set that comes out of an intersection is in id order whatever order went in, so the two
    /// cannot both hold. The selection wins - it is what the result IS, where the order is only how
    /// it is read - and the page is told (SortApplied) so it can say so rather than draw an arrow
    /// over rows that are not in that order. Only a property whose
    /// values have an order can be sorted on: a relation is a list, an embedded value is a document,
    /// and an array has no single key to sort by, so none of them are offered. Of the node's own
    /// fields, the created and changed dates sort (by their system property, on any type).
    /// </summary>
    static string orderClause(Datamodel dm, string? sortBy, bool descending) {
        if (string.IsNullOrEmpty(sortBy)) return "";
        string? codeName;
        if (metaColumns.FirstOrDefault(c => c.Key == sortBy) is { } field) {
            codeName = field.SortName;
        } else {
            if (!Guid.TryParse(sortBy, out var propertyId)) return "";
            codeName = dm.Properties.TryGetValue(propertyId, out var property) && isSortable(property) ? property.CodeName : null;
        }
        if (codeName == null) return "";
        return ".OrderBy(n => n." + codeName + (descending ? ", true)" : ")");
    }
    static bool isSortable(PropertyModel property) => property is not RelationPropertyModel && property.PropertyType is
        PropertyType.String or PropertyType.Integer or PropertyType.Long or PropertyType.Double or PropertyType.Float
        or PropertyType.Decimal or PropertyType.DateTime or PropertyType.DateTimeOffset or PropertyType.TimeSpan
        or PropertyType.Boolean or PropertyType.Guid or PropertyType.Reference;

    // Paging appended as text rather than through the query object: its Page operator passes the
    // numbers as query parameters, and the parameter list it builds them in is internal to the query
    // API, so the query string on its own would arrive with them unbound. (The facet query's own
    // Page writes literals and needs none of this.)
    static string paged(IQueryOfNodes<object, object> q, int pageIndex, int pageSize, string order = "")
        => q + order + ".Page(" + pageIndex.ToString(CultureInfo.InvariantCulture) + ", " + pageSize.ToString(CultureInfo.InvariantCulture) + ")";

    // ---- the table: one column per property ----

    /// <summary>
    /// A column of the table view: either one of the node's own fields or a property of its type.
    /// SortName is the system property a node field is sorted by, for the fields that have one.
    /// </summary>
    sealed record Column(string Key, string Name, string TypeName, PropertyModel? Property, string? SortName = null) {
        public bool Sortable => SortName != null || Property != null && isSortable(Property);
    }

    // Every node has these whatever its type, and on the base type ("all node types") they are the
    // only columns there are - the base type declares nothing but internal properties. The two dates
    // are indexed system properties of every node, so those two columns sort.
    static readonly Column[] metaColumns = [
        new("__type", "Type", "NodeType", null),
        new("__name", "Display name", "String", null),
        new("__id", "Id", "Guid", null),
        new("__address", "Address", "String", null),
        new("__created", "Created (UTC)", "DateTime", null, NodeConstants.SystemCreatedUtcPropertyName),
        new("__changed", "Changed (UTC)", "DateTime", null, NodeConstants.SystemChangedUtcPropertyName),
    ];

    /// <summary>
    /// The columns of the table, most identifying first: what the type shows itself by, then its own
    /// properties, then the inherited ones. Capped, because a wide type would otherwise make a table
    /// nobody can read out of a query nobody meant to run.
    /// </summary>
    static Column[] tableColumns(Datamodel dm, NodeTypeModel type) => [.. metaColumns, .. propertyColumns(dm, type).Take(maxTableColumns)];
    static IEnumerable<Column> propertyColumns(Datamodel dm, NodeTypeModel type) {
        return type.AllProperties.Values
            .Where(p => !p.Internal)
            .OrderBy(p => p.Id == NodeConstants.NamePropertyId ? 0 : 1)
            .ThenBy(p => p.NodeType == type.Id ? 0 : 1)
            .ThenBy(p => p.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(p => new Column(p.Id.ToString(), p.CodeName, typeNameOf(dm, p), p));
    }

    /// <summary>
    /// The columns a request wants: none for the list, the type's own table for the table view, and
    /// exactly the ones named - in the order named - when the page has chosen them in its column picker.
    /// A key that is not a column of this type is skipped rather than failing the query: the choice
    /// was made against the type as it was, and the type may have changed since.
    /// </summary>
    static Column[]? columnsFor(Datamodel dm, NodeTypeModel type, SearchPayload p) {
        if (!p.Table) return null;
        if (p.Columns == null) return tableColumns(dm, type);
        var all = metaColumns.Concat(propertyColumns(dm, type)).ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);
        return p.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Where(all.ContainsKey).Select(k => all[k]).ToArray();
    }

    /// <summary>Every column a type can show, uncapped: what the table's column picker picks from.</summary>
    object columnsOf(ColumnsPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var type = dm.NodeTypes[queriedType(dm, p.TypeId)];
        return new {
            TypeId = type.Id,
            TypeName = type.CodeName,
            Columns = metaColumns.Concat(propertyColumns(dm, type)).Select(c => new {
                c.Key,
                c.Name,
                Type = c.TypeName,
                c.Sortable,
                // a node field is nobody's; a property inherited from another type says whose
                DeclaredBy = c.Property == null || c.Property.NodeType == type.Id ? null
                    : dm.NodeTypes.TryGetValue(c.Property.NodeType, out var owner) ? owner.CodeName : null,
            }).ToArray(),
        };
    }
    static string typeNameOf(Datamodel dm, PropertyModel p) => p switch {
        RelationPropertyModel r => "Relation" + (dm.Relations.TryGetValue(r.RelationId, out var rel) ? " (" + rel.CodeName + ")" : ""),
        _ => p.PropertyType.ToString(),
    };

    /// <summary>
    /// What a cell of this column is edited with in the table's edit mode, or null when it is not a
    /// cell anyone can type into. A single scalar is; a list, a coordinate, a file, a relation, a
    /// reference and an embedded document are not - each of them is a control of its own, and the
    /// form beside the table is where they are edited.
    /// </summary>
    static string? cellEditor(PropertyModel? property) => property switch {
        null => null,
        _ when property.Internal => null,
        BooleanPropertyModel => "bool",
        IntegerPropertyModel i => i.IsEnum || i.LegalValues != null ? "enum" : "integer",
        LongPropertyModel => "integer",
        DoublePropertyModel or FloatPropertyModel or DecimalPropertyModel => "number",
        StringPropertyModel => "text",
        GuidPropertyModel => "guid",
        DateTimePropertyModel => "datetime",
        DateTimeOffsetPropertyModel => "datetimeoffset",
        TimeSpanPropertyModel => "timespan",
        _ => null,
    };

    /// <summary>The value behind an editable cell, in the same shape the node form sends and takes back.</summary>
    static object? editableValue(PropertyModel property, INodeDataExternal n) {
        n.TryGetValue(property.Id, out var value);
        return property switch {
            BooleanPropertyModel => value is bool b && b,
            IntegerPropertyModel => value is int i ? i : 0,
            LongPropertyModel => value is long l ? l : 0L,
            DoublePropertyModel => value is double d ? d : 0d,
            FloatPropertyModel => value is float f ? f : 0f,
            DecimalPropertyModel => value is decimal m ? m : 0m,
            StringPropertyModel => value as string ?? "",
            GuidPropertyModel => value is Guid g && g != Guid.Empty ? g.ToString() : "",
            DateTimePropertyModel => value is DateTime dt && dt != DateTime.MinValue ? utc(dt) : null,
            DateTimeOffsetPropertyModel => value is DateTimeOffset dto ? dto.ToString("O", CultureInfo.InvariantCulture) : null,
            TimeSpanPropertyModel => (value is TimeSpan ts ? ts : TimeSpan.Zero).ToString("c", CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    /// <summary>One cell. Relations are counted rather than listed: a row is not the place to read a list.</summary>
    static string cell(NodeStore s, Datamodel dm, INodeDataExternal n, Column column, int maxLength) {
        if (column.Property == null) {
            return column.Key switch {
                "__type" => typeName(dm, n),
                "__name" => nameTextOf(dm, n),
                "__id" => n.Id.ToString(),
                "__address" => n.Address ?? "",
                "__created" => utc(n.CreatedUtc),
                "__changed" => utc(n.ChangedUtc),
                _ => "",
            };
        }
        var property = column.Property;
        if (property is RelationPropertyModel) {
            try {
                var count = s.Datastore.GetRelatedCountFromPropertyId(property.Id, n.Id, adminContext);
                return count == 0 ? "" : count.ToString(CultureInfo.InvariantCulture);
            } catch {
                return "";
            }
        }
        if (!n.TryGetValue(property.Id, out var value)) return "";
        // a reference holds an id, which says nothing to whoever is reading the table
        if (property is ReferencePropertyModel && value is Guid one) return truncate(referenceName(s, dm, one), maxLength);
        if (property is ReferencesPropertyModel && value is Guid[] many) {
            return truncate(string.Join(", ", many.Take(maxReferencesInCell).Select(id => referenceName(s, dm, id))), maxLength);
        }
        return truncate(display(property, value), maxLength);
    }
    static string referenceName(NodeStore s, Datamodel dm, Guid id) {
        if (id == Guid.Empty) return "";
        return s.Datastore.TryGet(id, out var n, adminContext) ? nameTextOf(dm, n) : id.ToString();
    }
    static string utc(DateTime value) => value == default ? "" : value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // ---- the result set as a csv file ----

    /// <summary>
    /// Streams the matching set as csv: as much of it as the export asked for (CsvRows, from Page),
    /// which is normally more than the page on screen. Capped: this runs on the request thread and
    /// holds the store's read lock, so an unbounded export of a large database would be a way to
    /// stall it. The page says what the cap is, so a set larger than it is not silently trimmed.
    /// </summary>
    internal async Task WriteCsv(HttpContext http, SearchPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        var columns = columnsFor(dm, nodeType, p with { Table = true }) ?? tableColumns(dm, nodeType);
        var rows = p.CsvRows <= 0 ? maxCsvRows : Math.Min(p.CsvRows, maxCsvRows);
        // whatever the page is showing, an export reads no buckets: ask for none
        var queryString = queryFor(s, dm, p with { Facets = false }, typeId, Math.Max(0, p.Page), rows);
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(http.RequestAborted)); // a download given up on stops the query too
        // with a facet selection to apply the answer is a facet result and the rows are inside it;
        // with nothing to filter by there is no facet clause at all and the rows are the answer
        var nodes = (data as FacetQueryResultData)?.Result ?? data as IStoreNodeDataCollection
            ?? throw new Exception("The query did not return a collection of nodes. ");
        var name = nodeType.CodeName + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv";
        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = "attachment; filename=\"" + name + "\"";
        var writer = new StreamWriter(http.Response.Body, new System.Text.UTF8Encoding(true)); // BOM: spreadsheets read the file as utf-8 without being told
        await using (writer.ConfigureAwait(false)) {
            await writer.WriteAsync(csvRow(columns.Select(c => c.Name)));
            foreach (var n in nodes.NodeValues) {
                if (http.RequestAborted.IsCancellationRequested) return;
                await writer.WriteAsync(csvRow(columns.Select(c => cell(s, dm, n, c, int.MaxValue))));
            }
        }
    }
    /// <summary>
    /// Writes an older version's values back onto the node, as a new version.
    ///
    /// It is an ordinary write, not a rewind: the old version stays where it is in the log and the
    /// restore appears in the history above it, so restoring can itself be undone by restoring what
    /// was there before. What is written is what the history compares - the stored values and the
    /// meta - so afterwards the two versions read as equal.
    ///
    /// Three things are deliberately left out. Relations are not part of node data and are not in the
    /// history either. The culture and the revision type are what the node IS rather than what it
    /// holds. And the deleted flag is not restored: this page cannot show a deleted node, so
    /// restoring a version into deletion would leave the form on "Node not found" with no way back
    /// from here. The form says all three.
    /// </summary>
    async Task<object> restoreVersion(RestoreVersionPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var ctx = contextOf(s, p.Id, p.RevisionId);
        if (!s.Datastore.TryGet(p.Id, out var current, ctx)) throw new Exception("Node not found. ");
        if (!dm.NodeTypes.TryGetValue(current.NodeType, out var type)) throw new Exception("The node has a type that is not in the current data model. ");
        if (!long.TryParse(p.Timestamp, CultureInfo.InvariantCulture, out var timestamp)) throw new Exception("Not a version timestamp. ");
        var version = findVersion(s, p.Id, timestamp, p.MaxCount, ctx);
        var old = version.Node;
        if (old.NodeType != current.NodeType) throw new Exception("That version is of another node type and cannot be restored onto this node. ");
        var transaction = writerOf(s, ctx).CreateTransaction();
        var changed = 0;
        foreach (var property in type.AllProperties.Values) {
            if (property.Internal || property is RelationPropertyModel) continue;
            old.TryGetValue(property.Id, out var was);
            current.TryGetValue(property.Id, out var now);
            if (token(was) == token(now)) continue;
            if (was == null) transaction.ResetProperty(p.Id, property.Id);
            else transaction.UpdateProperty(p.Id, property.Id, was);
            changed++;
        }
        var meta = old.Meta ?? IInnerNodeMeta.Empty;
        var currentMeta = current.Meta ?? IInnerNodeMeta.Empty;
        var metaValues = new List<KeyValuePair<string, object>>();
        void restoreMeta(string name, object? was, object? now) {
            if (token(was) == token(now) || was == null) return;
            metaValues.Add(new(name, was));
        }
        restoreMeta(nameof(IInnerNodeMeta.CollectionId), meta.CollectionId, currentMeta.CollectionId);
        restoreMeta(nameof(IInnerNodeMeta.ReadAccess), meta.ReadAccess, currentMeta.ReadAccess);
        restoreMeta(nameof(IInnerNodeMeta.EditAccess), meta.EditAccess, currentMeta.EditAccess);
        restoreMeta(nameof(IInnerNodeMeta.EditViewAccess), meta.EditViewAccess, currentMeta.EditViewAccess);
        restoreMeta(nameof(IInnerNodeMeta.PublishAccess), meta.PublishAccess, currentMeta.PublishAccess);
        restoreMeta(nameof(IInnerNodeMeta.ReleaseUtc), meta.ReleaseUtc, currentMeta.ReleaseUtc);
        restoreMeta(nameof(IInnerNodeMeta.ExpireUtc), meta.ExpireUtc, currentMeta.ExpireUtc);
        if (metaValues.Count > 0) {
            if (current is NodeDataRevision rev && rev.RevisionId != Guid.Empty) transaction.UpdateMeta(p.Id, rev.RevisionId, [.. metaValues]);
            else transaction.UpdateMeta(p.Id, [.. metaValues]);
            changed += metaValues.Count;
        }
        if (changed == 0) return new { Changed = 0 };
        await transaction.ExecuteAsync();
        return new { Changed = changed };
    }

    /// <summary>
    /// The version of a node written at that log timestamp. The chain is walked the same way the
    /// history walks it, so a version the form is showing can always be found again; one that has
    /// fallen off the end of the chain since (a log rewrite) cannot, and says so.
    /// </summary>
    static NodeVersionData findVersion(NodeStore s, Guid nodeId, long timestamp, int maxCount, QueryContext? ctx = null) {
        var versions = s.Datastore.FindOlderVersions(nodeId, Math.Clamp(maxCount, 1, 500), ctx ?? adminContext);
        foreach (var version in versions) {
            if (version.Timestamp == timestamp) return version;
        }
        throw new Exception("That version is no longer reachable in the transaction log. ");
    }

    /// <summary>
    /// The file an older version of a node held, as a download. Replacing a file leaves the old one
    /// in the store, so this is usually still there; one that was removed, or swept up as redundant,
    /// is not, and answers 404 rather than a broken file.
    /// </summary>
    internal async Task<IResult> WriteVersionFile(HttpContext http, Guid storeId, Guid id, long timestamp, Guid propertyId, int maxCount, Guid? revisionId = null) {
        var s = store(storeId);
        if (!s.Datastore.Datamodel.Properties.TryGetValue(propertyId, out var property) || property is not FilePropertyModel) {
            return Results.Json(new { error = "That property is not a file. " }, RelatudeDBJsonOptions.Default, statusCode: 400);
        }
        var version = findVersion(s, id, timestamp, maxCount, contextOf(s, id, revisionId));
        if (!version.Node.TryGetValue(propertyId, out var value) || value is not FileValue file || file.IsEmpty) {
            return Results.Json(new { error = "That version held no file on this property. " }, RelatudeDBJsonOptions.Default, statusCode: 404);
        }
        if (!await s.Datastore.FileExistsAsync(file)) {
            return Results.Json(new { error = "The file of that version is no longer in the file store. " }, RelatudeDBJsonOptions.Default, statusCode: 404);
        }
        var stream = await s.Datastore.GetFileStream(file);
        return UIFiles.Serve(http, stream, file.Name, true, file.ContentType, true);
    }

    // ---- the bytes behind a file property: what the form previews ----

    /// <summary>
    /// Serves a file property: the file as it was uploaded, or an image adjusted to the asked for
    /// size - which for a video is a frame taken out of it. The form reads its previews from here
    /// rather than from the public url of the file, because the admin UI has to work on a database
    /// whose files are not published at all, and because it already knows who is asking.
    ///
    /// Conversions are not waited for beyond what the store itself waits: a variant that is not
    /// converted yet answers with the conversion engine's own status image and says so in
    /// X-Relatude-Ready, and the caller asks again until it is ready.
    /// </summary>
    internal async Task<IResult> WriteMedia(HttpContext http, Guid storeId, string? pathText, int? width, int? height, bool original) {
        var s = store(storeId);
        if (string.IsNullOrEmpty(pathText) || !PropertyPath.TryParse(pathText, out var path)) {
            return Results.Json(new { error = "Not a property path. " }, RelatudeDBJsonOptions.Default, statusCode: 400);
        }
        if (!s.Datastore.Datamodel.Properties.TryGetValue(path.PropertyId, out var property) || property is not FilePropertyModel) {
            return Results.Json(new { error = "The path does not point at a file property. " }, RelatudeDBJsonOptions.Default, statusCode: 400);
        }
        if (!s.Datastore.TryGetValue<FileValue>(path, out var file, adminContext) || file.IsEmpty) {
            return Results.Json(new { error = "The property holds no file. " }, RelatudeDBJsonOptions.Default, statusCode: 404);
        }
        if (original) { // what a video plays from, and what a format no converter reads is shown as
            var stream = await s.Datastore.GetFileStream(path, adminContext);
            return UIFiles.Serve(http, stream, file.Name, false, file.ContentType, true);
        }
        // no time for a video: the store takes its poster frame, else the frame a tenth of the way in
        var adj = new FileAdjustmentImage {
            Width = width is > 0 ? Math.Min(width.Value, maxPreviewSize) : null,
            Height = height is > 0 ? Math.Min(height.Value, maxPreviewSize) : null,
        };
        adj.BasicSanitization();
        var state = await s.Datastore.GetFileStreamAndState(path, adj, -1, adminContext, firstInQueue: true);
        http.Response.Headers["X-Relatude-Ready"] = state.IsReady ? "1" : "0";
        var name = Path.GetFileNameWithoutExtension(file.Name) + FileFormatUtil.GetExtensionWithDot(state.RequestedFormat);
        return UIFiles.Serve(http, state.Stream, name, false, FileFormatUtil.GetContentType(state.RequestedFormat), state.IsReady);
    }

    static string csvRow(IEnumerable<string> cells) {
        var sb = new System.Text.StringBuilder();
        var first = true;
        foreach (var value in cells) {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"'); // every field quoted: values hold commas, quotes and newlines
        }
        return sb.Append("\r\n").ToString();
    }

    /// <summary>
    /// One facet as the rail shows it. Empty buckets are dropped - a selected one never is, it has to
    /// stay clickable to be turned off - and what is left is trimmed to the values worth showing.
    /// </summary>
    internal static FacetView? facetView(Datamodel dm, Facets facets, bool expanded) {
        dm.Properties.TryGetValue(facets.PropertyId, out var property);
        var isRange = facets.IsRangeFacet == true;
        var values = facets.Values.Where(v => v.Count > 0 || v.Selected).ToList();
        if (values.Count == 0) return null;
        var total = values.Count;
        var limit = expanded ? maxFacetValuesExpanded : maxFacetValues;
        var truncated = values.Count > limit;
        if (truncated) {
            if (isRange) {
                // ranges are a scale, not a ranking: keep the first buckets in order, plus any selection
                var kept = values.Take(limit).ToHashSet();
                foreach (var v in values) if (v.Selected) kept.Add(v);
                values = [.. values.Where(kept.Contains)];
            } else {
                var kept = values.OrderByDescending(v => v.Selected).ThenByDescending(v => v.Count).Take(limit).ToHashSet();
                values = [.. values.Where(kept.Contains)];
            }
        }
        // a range is a scale and keeps the order it was generated in; everything else reads best
        // as a ranking, biggest bucket first
        if (!isRange) values = [.. values.OrderByDescending(v => v.Count)];
        return new FacetView {
            PropertyId = facets.PropertyId,
            CodeName = facets.CodeName ?? "",
            DisplayName = facets.DisplayName,
            ValueType = facets.ValueType.ToString(),
            IsRange = isRange,
            Truncated = truncated,
            TotalValues = total,
            Values = [.. values.Select(v => (object)new {
                Value = wire(v.Value),
                Value2 = wire(v.Value2),
                Display = facetValueLabel(property, v),
                v.Count,
                v.Selected,
            })],
        };
    }
    internal sealed class FacetView {
        public Guid PropertyId { get; init; }
        public string CodeName { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string ValueType { get; init; } = "";
        public bool IsRange { get; init; }
        public bool Truncated { get; init; }
        public int TotalValues { get; init; }
        public object[] Values { get; init; } = [];
    }

    // What a bucket is called. The engine names the ones only it can name - enum members, related and
    // referenced nodes - and everything else is formatted here, because FacetValue.ToString renders
    // values in the server's culture and a range as "from - to" with no thought for the type.
    static string facetValueLabel(PropertyModel? property, FacetValue v) {
        if (v.ExplicitDisplayName != null) return v.ExplicitDisplayName;
        if (v.Value == null) return "(none)";
        var from = display(property, v.Value);
        if (v.Value2 == null) return from;
        return from + " – " + display(property, v.Value2);
    }

    /// <summary>One hit as the result list shows it: what it is, and enough of it to recognize it by.</summary>
    static object hitView(Datamodel dm, INodeDataExternal n, TermSet terms) => hitView(dm, n, terms, null, null, 0, false);
    static object hitView(Datamodel dm, INodeDataExternal n, TermSet terms, NodeStore? s, Column[]? columns, int maxLength, bool edit) {
        dm.NodeTypes.TryGetValue(n.NodeType, out var type);
        var (name, nameProperty) = nameOf(dm, n);
        var searching = terms.Terms.Length > 0;
        // the table carries a value per column and the list a few telling ones; a row never needs both
        var summary = new List<object>();
        object? snippet = null;
        if (type != null && columns == null) {
            var shown = new HashSet<Guid>(); // already in the title
            if (nameProperty.HasValue) shown.Add(nameProperty.Value);
            var candidates = new List<(PropertyModel Property, string Text)>();
            foreach (var property in type.AllProperties.Values.OrderBy(p => p.CodeName, StringComparer.OrdinalIgnoreCase)) {
                if (candidates.Count >= (searching ? maxSampledProperties : maxSummaryValues)) break;
                if (property.Internal || shown.Contains(property.Id)) continue;
                if (!isSummaryType(property.PropertyType)) continue;
                if (!n.TryGetValue(property.Id, out var value)) continue;
                var text = display(property, value);
                if (string.IsNullOrWhiteSpace(text)) continue;
                candidates.Add((property, text));
            }
            // With a search on, the first value actually holding one of the searched words becomes the
            // snippet: the line that says why this node is in the result, sampled around the match by
            // the engine's own TextSample. Its property is then left out of the summary underneath,
            // which would repeat it in a worse form - a truncated head that may not even reach the word.
            Guid? snippetProperty = null;
            if (searching) {
                foreach (var (property, text) in candidates) {
                    var sample = new TextSample(terms, text, snippetLength);
                    if (!matched(sample)) continue;
                    snippet = new { property.CodeName, Value = sampleText(sample), Sample = sampleView(sample) };
                    snippetProperty = property.Id;
                    break;
                }
            }
            foreach (var (property, text) in candidates) {
                if (summary.Count >= maxSummaryValues) break;
                if (property.Id == snippetProperty) continue;
                summary.Add(new { property.CodeName, Value = truncate(text, summaryValueLength) });
            }
        }
        // the name is where a search matches most often, and it is never sampled away: the whole name
        // is kept and only marked (TextSample clamps the sample length to the text it is given)
        var nameSample = searching && name.Length > 0 ? new TextSample(terms, name, name.Length) : null;
        return new {
            n.Id,
            IntId = n.__Id,
            TypeId = n.NodeType,
            TypeName = type?.CodeName ?? n.NodeType.ToString(),
            Name = name,
            NameSample = nameSample != null && matched(nameSample) ? sampleView(nameSample) : null,
            Snippet = snippet,
            n.Address,
            CreatedUtc = n.CreatedUtc,
            ChangedUtc = n.ChangedUtc,
            Summary = summary,
            Cells = columns == null || s == null ? null : columns.Select(c => cell(s, dm, n, c, maxLength)).ToArray(),
            // the values behind the cells, in the shape the form editors take them, so a table in
            // edit mode types a value rather than re-parsing what a cell happens to display
            Values = !edit || columns == null ? null : columns
                .Where(c => cellEditor(c.Property) != null)
                .ToDictionary(c => c.Key, c => editableValue(c.Property!, n)),
        };
    }

    /// <summary>
    /// The words a hit is marked on: the search text as the index reads it. <see cref="TermSet.Parse"/>
    /// strips the operators, so the wildcard <see cref="applyMatch"/> appends is gone and "cor*"
    /// marks the "cor" of "cork" - the part the index actually matched. It is given the MARKED text
    /// rather than what was typed, so the terms carry the same flags the search ran with: a fuzzy
    /// term is what lets <see cref="TextSample"/> mark a word that is only nearly the one searched for.
    /// The word length limits are the model's defaults rather than any one property's: a hit is
    /// sampled from whichever property holds the text, and they may each say something different.
    /// </summary>
    static TermSet termsOf(string? text) => string.IsNullOrWhiteSpace(text) ? TermSet.Empty
        : TermSet.Parse(text, StringPropertyModel.DefaultMinWordLength, StringPropertyModel.DefaultMaxWordLength, allowInfix: true);

    static bool matched(TextSample sample) => sample.Fragments.Any(f => f.IsMatch);

    /// <summary>
    /// A <see cref="TextSample"/> as the page renders it: the fragments in order, the matching ones
    /// flagged, and whether text was cut off at either end. The client joins the fragments with
    /// nothing between them - <see cref="TextSample.FormatSample"/> puts a space between every
    /// fragment, which would split the word the match sits inside ("cor k").
    /// </summary>
    static object sampleView(TextSample sample) => new {
        Fragments = sample.Fragments.Select(f => new { Text = f.Fragment, f.IsMatch }).ToArray(),
        sample.CutAtStart,
        sample.CutAtEnd,
    };

    /// <summary>The sampled text as one string, ellipses and all: what the marked-up line reads as.</summary>
    static string sampleText(TextSample sample)
        => (sample.CutAtStart ? "…" : "") + string.Concat(sample.Fragments.Select(f => f.Fragment)) + (sample.CutAtEnd ? "…" : "");
    static bool isSummaryType(PropertyType t) => t is PropertyType.String or PropertyType.StringArray or PropertyType.Integer
        or PropertyType.Long or PropertyType.Double or PropertyType.Float or PropertyType.Decimal
        or PropertyType.Boolean or PropertyType.DateTime or PropertyType.DateTimeOffset or PropertyType.TimeSpan;
    static string truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
    static string nameTextOf(Datamodel dm, INodeData n) => nameOf(dm, n).Name;

    // What a node is shown by: its name (IName.Name, NodeName), and the caller is told it came from that property, to
    // keep it out of the summary line underneath. Nothing is guessed: a node without one shows its address or its id.
    internal static (string Name, Guid? FromProperty) nameOf(Datamodel dm, INodeData n, Func<Guid, bool>? shown = null) {
        if (shown == null || shown(NodeConstants.NamePropertyId)) {
            if (NodeName.Of(n) is { } name) return (name.Trim(), NodeConstants.NamePropertyId);
        }
        // a reader limited to the properties it is shown (an endpoint's facet search) gets no address, which
        // no endpoint exposes, and no guid in place of a name: a card with nothing to say says nothing
        if (shown != null) return ("", null);
        if (!string.IsNullOrWhiteSpace(n.Address)) return (n.Address!, null);
        return (n.Id.ToString(), null);
    }

    // ---- one node, as a form ----

    object node(NodePayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!s.Datastore.TryGet(p.Id, out var n, contextOf(s, p.Id, p.RevisionId))) throw new Exception("Node not found. ");
        if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type)) throw new Exception("The node has a type that is not in the current data model. ");
        var revision = n as NodeDataRevision;
        var properties = type.AllProperties.Values
            .Where(property => !property.Internal)
            .OrderBy(property => property is RelationPropertyModel ? 1 : 0) // relations last: they are lists, not fields
            .ThenBy(property => property.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(property => propertyView(s, dm, type, n, property))
            .ToArray();
        return new {
            n.Id,
            IntId = n.__Id,
            TypeId = type.Id,
            TypeName = type.CodeName,
            type.FullName,
            Name = nameTextOf(dm, n),
            n.Address,
            CreatedUtc = n.CreatedUtc,
            ChangedUtc = n.ChangedUtc,
            RevisionId = revision != null && revision.RevisionId != Guid.Empty ? revision.RevisionId.ToString() : null,
            RevisionType = revision != null && revision.RevisionId != Guid.Empty ? revision.RevisionType.ToString() : null,
            CultureCode = n.Meta?.CultureId is Guid culture && culture != Guid.Empty
                ? (s.Datastore.TryGet(culture, out var c, adminContext) && c.TryGetValue(NodeConstants.NativeCulturePropertyCultureCode, out var code) ? code as string : null) ?? culture.ToString()
                : null,
            Properties = properties,
        };
    }

    /// <summary>
    /// Several nodes as forms, for the form that edits a selection together. A node that is gone is
    /// left out rather than failing the lot: a selection made from a list is stale the moment
    /// something else deletes one of its rows, and the rest are still worth editing.
    /// </summary>
    object nodes(NodesPayload p) {
        var s = store(p.StoreId);
        var list = new List<object>();
        // by internal id, which is what a selection made in a picture holds; these are the few hundred
        // a form reads to build itself, so turning them into guids here costs nothing
        foreach (var intId in intIdsOf(p.IntIds).Distinct()) {
            if (!s.Datastore.TryGetGuid(intId, out var guid, adminContext)) continue;
            list.Add(node(new NodePayload(p.StoreId, guid)));
        }
        foreach (var id in (p.Ids ?? []).Distinct()) {
            if (!s.Datastore.Exists(id, adminContext)) continue;
            list.Add(node(new NodePayload(p.StoreId, id)));
        }
        return list;
    }

    /// <summary>Int32 little-endian bytes back into ids; nothing at all when none were sent.</summary>
    static int[] intIdsOf(byte[]? bytes) {
        if (bytes == null || bytes.Length < 4) return [];
        var ids = new int[bytes.Length / 4];
        for (var i = 0; i < ids.Length; i++) ids[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * 4, 4));
        return ids;
    }

    // ---- the node's meta: who may see it, when it is live, which revision and culture it is ----

    /// <summary>
    /// The meta of one node, with every guid explained. An access guid is a group: the well known
    /// ones have names, any other is looked up as a node; the read and edit-view guids are also
    /// resolved the way the query filter resolves them (node, then the type's default, then the
    /// database's), so the page can say what actually applies when the node itself says nothing.
    /// </summary>
    object nodeMeta(NodePayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!s.Datastore.TryGet(p.Id, out var n, contextOf(s, p.Id, p.RevisionId))) throw new Exception("Node not found. ");
        dm.NodeTypes.TryGetValue(n.NodeType, out var type);
        var meta = n.Meta ?? IInnerNodeMeta.Empty;
        var settings = _server.Containers.TryGetValue(p.StoreId, out var c) ? c.Settings.LocalSettings : null;
        var storeDefault = settings?.DefaultReadAccess;
        // the groups the node's collection names, which come after the type's and before the database's
        var collection = meta.CollectionId != Guid.Empty && s.Datastore.TryGet(meta.CollectionId, out var inCollection, adminContext) ? inCollection : null;
        Guid? ofCollection(Guid propertyId) => collection != null && collection.TryGetValue(propertyId, out var named) && named is Guid group ? group : null;
        return new {
            n.Id,
            IntId = n.__Id,
            TypeName = type?.CodeName,
            Name = nameTextOf(dm, n),
            n.Address,
            n.AutoAddress,
            n.CreatedUtc,
            n.ChangedUtc,
            // an empty meta is not stored at all - the most common case, and worth saying
            Stored = n.Meta != null,
            HasRevisions = n is NodeDataRevision { RevisionId: var revisionId } && revisionId != Guid.Empty,
            RevisionId = n is NodeDataRevision rev && rev.RevisionId != Guid.Empty ? rev.RevisionId.ToString() : null,
            RevisionType = n.RevisionType.ToString(),
            n.RevisionKey,
            Culture = idView(s, meta.CultureId),
            Collection = idView(s, meta.CollectionId),
            ReadAccess = accessView(s, meta.ReadAccess, type?.EffectiveReadAccess, ofCollection(NodeConstants.NativeCollectionPropertyDefaultReadAccess), storeDefault),
            EditViewAccess = accessView(s, meta.EditViewAccess, type?.EffectiveEditViewAccess, ofCollection(NodeConstants.NativeCollectionPropertyDefaultEditViewAccess), storeDefault),
            EditAccess = accessView(s, meta.EditAccess, type?.EffectiveEditAccess, ofCollection(NodeConstants.NativeCollectionPropertyDefaultEditAccess), settings?.DefaultWriteAccess),
            PublishAccess = accessView(s, meta.PublishAccess, type?.EffectivePublishAccess, ofCollection(NodeConstants.NativeCollectionPropertyDefaultPublishAccess), settings?.DefaultWriteAccess),
            meta.Deleted,
            CreatedBy = idView(s, meta.CreatedBy),
            ChangedBy = idView(s, meta.ChangedBy),
            meta.ReleaseUtc,
            meta.ExpireUtc,
        };
    }

    // the groups every database has, by name
    static string? wellKnownGroup(Guid id) {
        if (id == NodeConstants.UserGroupUnspecified) return "Unspecified";
        if (id == NodeConstants.UserGroupEveryone) return "Everyone";
        if (id == NodeConstants.UserGroupMember) return "Members";
        if (id == NodeConstants.UserGroupAdmins) return "Administrators";
        return null;
    }
    static string? nameOfId(NodeStore s, Guid id) {
        if (id == Guid.Empty) return null;
        if (wellKnownGroup(id) is string group) return group;
        return s.Datastore.TryGet(id, out var n, adminContext) ? NodeName.Of(n) : null;
    }
    static object idView(NodeStore s, Guid id) => new { Value = id == Guid.Empty ? null : id.ToString(), Name = nameOfId(s, id) };
    // mirrors NodeTypesByIds.MayRead: the node's own value, else the type's default, else its collection's, else the database's
    static object accessView(NodeStore s, Guid fromMeta, Guid? fromType, Guid? fromCollection, Native.SystemGroupType? fromSettings) {
        Guid effective;
        string source;
        if (fromMeta != NodeConstants.UserGroupUnspecified) (effective, source) = (fromMeta, "node");
        else if (fromType is Guid t && t != NodeConstants.UserGroupUnspecified) (effective, source) = (t, "type");
        else if (fromCollection is Guid col && col != NodeConstants.UserGroupUnspecified) (effective, source) = (col, "collection");
        else if (fromSettings is Native.SystemGroupType g) {
            effective = g switch {
                Native.SystemGroupType.Member => NodeConstants.UserGroupMember,
                Native.SystemGroupType.Admins => NodeConstants.UserGroupAdmins,
                _ => NodeConstants.UserGroupEveryone,
            };
            source = "database";
        } else (effective, source) = (Guid.Empty, "none");
        return new {
            Value = fromMeta == Guid.Empty ? null : fromMeta.ToString(),
            Name = nameOfId(s, fromMeta),
            Effective = effective == Guid.Empty ? null : effective.ToString(),
            EffectiveName = nameOfId(s, effective),
            EffectiveSource = source,
        };
    }

    /// <summary>
    /// Writes the meta values that changed. The keys are the meta property names the store's
    /// UpdateMeta accepts; culture and revision key are not among them (they identify the revision
    /// rather than describe it), and the two audit guids are left alone here on purpose.
    /// </summary>
    object saveMeta(SaveMetaPayload p) {
        var s = store(p.StoreId);
        if (!s.Datastore.TryGet(p.Id, out var n, contextOf(s, p.Id, p.RevisionId))) throw new Exception("Node not found. ");
        var values = new List<KeyValuePair<string, object>>();
        foreach (var (key, json) in p.Values ?? []) {
            object value = key switch {
                nameof(IInnerNodeMeta.CollectionId) or nameof(IInnerNodeMeta.ReadAccess) or nameof(IInnerNodeMeta.EditAccess)
                    or nameof(IInnerNodeMeta.EditViewAccess) or nameof(IInnerNodeMeta.PublishAccess) => metaGuid(json),
                nameof(IInnerNodeMeta.Deleted) => json.ValueKind == JsonValueKind.True,
                nameof(IInnerNodeMeta.ReleaseUtc) or nameof(IInnerNodeMeta.ExpireUtc) => metaDate(json)!,
                _ => throw new Exception("The meta property \"" + key + "\" cannot be written here. "),
            };
            values.Add(new(key, value));
        }
        if (values.Count == 0) return new { Changed = 0 };
        if (n is NodeDataRevision rev && rev.RevisionId != Guid.Empty) s.UpdateMeta(p.Id, rev.RevisionId, [.. values]);
        else s.UpdateMeta(p.Id, [.. values]);
        return new { Changed = values.Count };
    }
    static Guid metaGuid(JsonElement json) {
        if (json.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return Guid.Empty;
        var text = json.GetString();
        if (string.IsNullOrWhiteSpace(text)) return Guid.Empty;
        return Guid.TryParse(text, out var g) ? g : throw new Exception("\"" + text + "\" is not a guid. ");
    }
    // a date arrives as the ISO text a datetime-local field produces, without a zone: it is UTC, as the store keeps them
    static object? metaDate(JsonElement json) {
        if (json.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var text = json.GetString();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
            throw new Exception("\"" + text + "\" is not a date. ");
        return (DateTime?)dt;
    }

    // ---- the node's history: its older versions, read off the transaction log ----

    /// <summary>
    /// The versions of a node, newest first, each with what changed when it was written: the
    /// current version first, compared with the newest older one, then every older version
    /// compared with the one before it. The oldest reachable version has nothing to compare
    /// against, so it lists its values and no changes. Relations are not part of node data and are
    /// not in the history; a property no longer in the data model is shown by its id.
    /// </summary>
    object nodeVersions(VersionsPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var ctx = contextOf(s, p.Id, p.RevisionId);
        if (!s.Datastore.TryGet(p.Id, out var current, ctx)) throw new Exception("Node not found. ");
        var maxCount = Math.Clamp(p.MaxCount, 1, 500);
        var versions = s.Datastore.FindOlderVersions(p.Id, maxCount, ctx);
        var rows = new List<object> { versionRow(dm, current, versions.Length > 0 ? versions[0].Node : null, null) };
        for (var i = 0; i < versions.Length; i++) {
            rows.Add(versionRow(dm, versions[i].Node, i + 1 < versions.Length ? versions[i + 1].Node : null, versions[i]));
        }
        return new {
            Rows = rows,
            Count = versions.Length,
            // exactly as many as asked for means there may be more behind them
            MayHaveMore = versions.Length >= maxCount,
        };
    }

    static object versionRow(Datamodel dm, INodeDataExternal node, INodeDataExternal? older, NodeVersionData? data) {
        dm.NodeTypes.TryGetValue(node.NodeType, out var type);
        // every property either version has a value for, model order first, then anything not in the model
        var known = type?.AllProperties.Values.Where(property => !property.Internal && property is not RelationPropertyModel)
            .OrderBy(property => property.CodeName, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        // anything the model knows but leaves out above (internal properties, relations) stays out;
        // what is left is a property the model no longer has
        var modelIds = type?.AllProperties.Keys.ToHashSet() ?? [];
        var unknownIds = node.Values.Select(v => v.PropertyId).Concat(older?.Values.Select(v => v.PropertyId) ?? [])
            .Where(id => !modelIds.Contains(id)).Distinct().OrderBy(id => id).ToList();
        var values = new List<object>();
        var changes = older == null ? null : new List<object>();
        foreach (var property in known) values.Add(versionValue(property, property.CodeName, node, older, changes));
        foreach (var id in unknownIds) values.Add(versionValue(null, id.ToString(), node, older, changes));
        // the meta is part of the node record too, and a write that only changed it (a delete flag,
        // an access group) would otherwise show as a version with no changes at all
        var meta = node.Meta ?? IInnerNodeMeta.Empty;
        var olderMeta = older?.Meta ?? IInnerNodeMeta.Empty;
        foreach (var (name, now, was) in new (string, object?, object?)[] {
            ("Deleted", meta.Deleted, olderMeta.Deleted),
            ("ReadAccess", meta.ReadAccess, olderMeta.ReadAccess),
            ("EditAccess", meta.EditAccess, olderMeta.EditAccess),
            ("EditViewAccess", meta.EditViewAccess, olderMeta.EditViewAccess),
            ("PublishAccess", meta.PublishAccess, olderMeta.PublishAccess),
            ("CollectionId", meta.CollectionId, olderMeta.CollectionId),
            ("CultureId", meta.CultureId, olderMeta.CultureId),
            ("RevisionType", meta.RevisionType.ToString(), olderMeta.RevisionType.ToString()),
            ("ReleaseUtc", meta.ReleaseUtc, olderMeta.ReleaseUtc),
            ("ExpireUtc", meta.ExpireUtc, olderMeta.ExpireUtc),
        }) {
            var shown = now is Guid g ? (wellKnownGroup(g) ?? display(null, g)) : display(null, now);
            if (older != null && token(now) != token(was)) {
                changes!.Add(new { Name = "Meta." + name, From = was is Guid wg ? (wellKnownGroup(wg) ?? display(null, wg)) : display(null, was), To = shown });
            }
            values.Add(new { Name = "Meta." + name, Type = "meta", Value = shown });
        }
        return new {
            Current = data == null,
            Timestamp = data?.Timestamp.ToString(CultureInfo.InvariantCulture),
            Utc = data?.EstimatedCreationUtc ?? node.ChangedUtc,
            data?.Source,
            TypeName = type?.CodeName ?? node.NodeType.ToString(),
            Name = nameTextOf(dm, node),
            Values = values,
            Changes = changes,
        };
    }
    static object versionValue(PropertyModel? property, string name, INodeDataExternal node, INodeDataExternal? older, List<object>? changes) {
        node.TryGetValue(property?.Id ?? Guid.Parse(name), out var value);
        var shown = display(property, value);
        if (older != null) {
            older.TryGetValue(property?.Id ?? Guid.Parse(name), out var was);
            if (token(value) != token(was)) changes!.Add(new { Name = name, From = display(property, was), To = shown });
        }
        // A file of an older version can usually still be fetched: replacing a file leaves the old
        // one in the store (only removing one deletes it), which is what makes an old version worth
        // downloading at all. The property id is what the download route addresses it by; whether
        // the bytes are really still there is answered there rather than by a store lookup per value.
        var file = value as FileValue;
        return new {
            Name = name,
            Type = property?.PropertyType.ToString(),
            Value = shown,
            PropertyId = property?.Id,
            File = file == null || file.IsEmpty ? null : new { file.Name, file.Size, file.ContentType },
        };
    }
    // equality for the history diff: whatever identifies the value, never its display text (two
    // different dates can display the same, and two identical files can have different display)
    static string token(object? v) => v switch {
        null => "",
        string[] a => "s:" + string.Join('', a),
        Guid[] a => "g:" + string.Join('', a),
        int[] a => "i:" + string.Join('', a),
        byte[] a => "b:" + a.Length + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(a)),
        float[] a => "f:" + a.Length + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()))),
        FileValue f => f.IsEmpty ? "" : "file:" + f.FileId + ":" + f.Hash + ":" + f.Name,
        IInnerNodeDataMap m => "inner:" + string.Join('', m.Select(inner => inner.Id + "=" + string.Join('', inner.Values.Select(e => e.PropertyId + ":" + token(e.Value))))),
        GeoCoordinate g => g.IsEmpty ? "" : "geo:" + g.Latitude.ToString("R", CultureInfo.InvariantCulture) + "," + g.Longitude.ToString("R", CultureInfo.InvariantCulture),
        PasswordValue p => passwordKey(p),
        _ => wire(v) ?? "",
    };

    static PropertyView propertyView(NodeStore s, Datamodel dm, NodeTypeModel type, INodeDataExternal n, PropertyModel property) {
        var view = new PropertyView {
            Id = property.Id,
            Name = property.CodeName,
            Type = property.PropertyType.ToString(),
            DeclaredBy = dm.NodeTypes.TryGetValue(property.NodeType, out var owner) ? owner.CodeName : null,
            OwnerTypeId = property.NodeType,
            Notes = [.. notes(property, type)],
            Indexed = property.Indexed,
            WordIndex = property is StringPropertyModel ws && ws.IndexedByWords,
            SemanticIndex = property is StringPropertyModel ss && ss.IndexedBySemantic,
            Unique = property.UniqueValues,
        };
        n.TryGetValue(property.Id, out var value);
        switch (property) {
            case RelationPropertyModel relation: {
                    view.Editor = "relation";
                    view.IsMany = relation.IsMany;
                    view.TargetTypes = [.. relatedTypes(dm, relation).Select(t => (object)new { t.Id, Name = t.CodeName })];
                    view.Targets = [.. related(s, property.Id, n.Id).Select(r => (object)new { r.Id, Name = nameTextOf(dm, r), TypeName = typeName(dm, r) })];
                    break;
                }
            case ReferencesPropertyModel references: {
                    view.Editor = "references";
                    view.TargetTypes = [.. references.NodeTypes.Where(dm.NodeTypes.ContainsKey).Select(id => (object)new { Id = id, Name = dm.NodeTypes[id].CodeName })];
                    var ids = value as Guid[] ?? [];
                    view.Value = ids.Select(g => g.ToString()).ToArray();
                    view.Targets = [.. describe(s, dm, ids)];
                    break;
                }
            case ReferencePropertyModel reference: {
                    view.Editor = "reference";
                    view.TargetTypes = [.. reference.NodeTypes.Where(dm.NodeTypes.ContainsKey).Select(id => (object)new { Id = id, Name = dm.NodeTypes[id].CodeName })];
                    var id = value is Guid g ? g : Guid.Empty;
                    view.Value = id == Guid.Empty ? null : id.ToString();
                    view.Targets = id == Guid.Empty ? [] : [.. describe(s, dm, [id])];
                    break;
                }
            case EmbeddedPropertyModel emb: {
                    // Inner nodes are a document inside the node. Each one is described the way the
                    // node itself is - its own properties as fields - so the same form renders them,
                    // and the whole list is written back as one (see saveEmbedded).
                    view.Editor = "embedded";
                    var map = value as IInnerNodeDataMap;
                    view.Info = map == null || map.Count == 0 ? "empty"
                        : map.Count + (map.Count == 1 ? " inner node" : " inner nodes");
                    view.TargetTypes = [.. innerTypes(dm, emb).Select(t => (object)new { t.Id, Name = t.CodeName })];
                    view.MaxCount = emb.EmbeddedValueType == EmbeddedValueType.InnerNode ? 1 : emb.MaxCount > 0 ? emb.MaxCount : null;
                    var embedded = new PropertyPath(n.Id, property.Id);
                    view.Value = map == null ? [] : map.Take(maxInnerNodesShown).Select(inner => (object)new {
                        inner.Id,
                        TypeId = inner.NodeType,
                        TypeName = typeName(dm, inner),
                        // an inner node is addressed through the property it hangs off, so a file
                        // inside one is previewable in the same way as a file on the node itself
                        Values = innerValues(dm, inner, embedded.CreatePathToInnerNode(inner.Id)),
                        Fields = innerFields(s, dm, inner),
                    }).ToArray();
                    if (map != null && map.Count > maxInnerNodesShown) view.ReadOnly = true; // a list this long is not edited a row at a time
                    break;
                }
            case FilePropertyModel: {
                    view.Editor = "file";
                    // the field is editable, but not through the form's Save: uploading is a write of
                    // its own (query.fileCommit), because the bytes have to reach the file store
                    // before there is a value to put on the node at all
                    view.ReadOnly = false;
                    var file = value as FileValue;
                    view.Value = file == null || file.IsEmpty ? null : fileView(file, new PropertyPath(n.Id, property.Id));
                    break;
                }
            case ByteArrayPropertyModel: {
                    view.Editor = "binary";
                    view.ReadOnly = true;
                    var bytes = value as byte[];
                    view.Info = bytes == null || bytes.Length == 0 ? "empty" : bytes.Length.To1000N() + " bytes";
                    break;
                }
            case FloatArrayPropertyModel: {
                    view.Editor = "vector";
                    view.ReadOnly = true;
                    var vector = value as float[];
                    view.Info = vector == null || vector.Length == 0 ? "empty" : vector.Length.To1000N() + " dimensions";
                    break;
                }
            case PasswordPropertyModel passwordProperty: {
                    // whether there is a password and how it is kept, never the password nor its stored form; a new
                    // one is posted as { set, storage }, and { clear: true } takes it away
                    view.Editor = "password";
                    var password = value as PasswordValue;
                    view.Value = new { IsSet = password?.IsSet == true, Storage = password?.Storage?.ToString() };
                    view.Options = [.. Enum.GetValues<PasswordStorage>().Where(passwordProperty.Allows).Select(p => (object)new { Value = p.ToString(), Label = passwordStorageLabel(p) })];
                    view.Min = passwordProperty.MinLength;
                    view.MaxLength = passwordProperty.MaxLength;
                    break;
                }
            case GeoCoordinatePropertyModel: {
                    view.Editor = "geo";
                    var geo = value is GeoCoordinate c ? c : GeoCoordinate.Empty;
                    view.Value = geo.IsEmpty ? null : new { geo.Latitude, geo.Longitude };
                    break;
                }
            case IntegerPropertyModel integer: {
                    view.Editor = integer.IsEnum || integer.LegalValues != null ? "enum" : "integer";
                    view.Options = choices(integer.LegalValues, integer.LegalValueNames);
                    view.Min = integer.MinValue == int.MinValue ? null : integer.MinValue;
                    view.Max = integer.MaxValue == int.MaxValue ? null : integer.MaxValue;
                    view.Value = value is int i ? i : 0;
                    break;
                }
            case EnumArrayPropertyModel enums: {
                    view.Editor = "enumList";
                    view.Options = choices(enums.LegalValues, enums.LegalValueNames);
                    view.Value = value as int[] ?? [];
                    break;
                }
            case StringPropertyModel str: {
                    var code = str.StringType is not (StringValueType.AnyString or StringValueType.SingleLineText or StringValueType.MultiLineText);
                    var text = value as string ?? "";
                    view.Editor = code ? "code" : "text";
                    view.Language = code ? str.StringType.ToString() : null;
                    // Plain text the model calls one line or several is shown so. For any other, nothing in
                    // the model says whether a string is a heading or an article, so it is read off what the
                    // property does: one that is value indexed is sorted, filtered and faceted on, which no
                    // article body ever is - and off the value itself, since a field already holding several
                    // lines needs several lines to edit in.
                    view.Multiline = str.StringType switch {
                        StringValueType.SingleLineText => text.Contains('\n'),
                        StringValueType.MultiLineText => true,
                        _ => code || text.Length > 120 || text.Contains('\n') || (!str.Indexed && str.MaxLength > 255),
                    };
                    view.MaxLength = str.MaxLength == int.MaxValue ? null : str.MaxLength;
                    view.Pattern = str.RegularExpression;
                    view.Choices = str.LegalValues;
                    view.Value = text;
                    break;
                }
            case StringArrayPropertyModel: {
                    view.Editor = "stringList";
                    view.Value = value as string[] ?? [];
                    break;
                }
            case GuidArrayPropertyModel: {
                    view.Editor = "guidList";
                    view.Value = (value as Guid[] ?? []).Select(g => g.ToString()).ToArray();
                    break;
                }
            case BooleanPropertyModel: {
                    view.Editor = "bool";
                    view.Value = value is bool b && b;
                    break;
                }
            case LongPropertyModel: {
                    view.Editor = "integer";
                    // a long past 2^53 does not survive a javascript number, so it travels as text
                    view.Value = (value is long l ? l : 0L).ToString(CultureInfo.InvariantCulture);
                    break;
                }
            case DecimalPropertyModel: {
                    view.Editor = "number";
                    view.Value = (value is decimal d ? d : 0m).ToString(CultureInfo.InvariantCulture);
                    break;
                }
            case DoublePropertyModel: {
                    view.Editor = "number";
                    view.Value = value is double d ? d : 0d;
                    break;
                }
            case FloatPropertyModel: {
                    view.Editor = "number";
                    view.Value = value is float f ? f : 0f;
                    break;
                }
            case DateTimePropertyModel: {
                    view.Editor = "datetime";
                    view.Value = value is DateTime dt && dt != default ? dt.ToString("O", CultureInfo.InvariantCulture) : null;
                    break;
                }
            case DateTimeOffsetPropertyModel: {
                    view.Editor = "datetimeoffset";
                    view.Value = value is DateTimeOffset dto && dto != default ? dto.ToString("O", CultureInfo.InvariantCulture) : null;
                    break;
                }
            case TimeSpanPropertyModel: {
                    view.Editor = "timespan";
                    view.Value = (value is TimeSpan ts ? ts : TimeSpan.Zero).ToString("c", CultureInfo.InvariantCulture);
                    break;
                }
            case GuidPropertyModel: {
                    view.Editor = "guid";
                    var id = value is Guid g ? g : Guid.Empty;
                    view.Value = id == Guid.Empty ? "" : id.ToString();
                    break;
                }
            default: {
                    view.Editor = "unsupported";
                    view.ReadOnly = true;
                    view.Info = property.PropertyType.ToString();
                    break;
                }
        }
        return view;
    }

    sealed class PropertyView {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public string Type { get; init; } = "";
        public string? DeclaredBy { get; init; }
        /// <summary>The type that declares the property: what the model editor opens when the form links to it.</summary>
        public Guid OwnerTypeId { get; init; }
        public string[] Notes { get; init; } = [];
        // the index marks, as flags rather than as words: every page that shows a property shows the
        // same three icons, and a string has to be read to be understood
        public bool Indexed { get; init; }
        public bool WordIndex { get; init; }
        public bool SemanticIndex { get; init; }
        public bool Unique { get; init; }
        public string Editor { get; set; } = "text";
        public bool ReadOnly { get; set; }
        public object? Value { get; set; }
        public object[]? Options { get; set; }
        /// <summary>The legal values of a text property, for a select instead of a free text field.</summary>
        public string[]? Choices { get; set; }
        public object[]? Targets { get; set; }
        public object[]? TargetTypes { get; set; }
        public int? MaxCount { get; set; }
        public bool? IsMany { get; set; }
        public bool? Multiline { get; set; }
        public string? Language { get; set; }
        public int? MaxLength { get; set; }
        public int? Min { get; set; }
        public int? Max { get; set; }
        public string? Pattern { get; set; }
        public string? Info { get; set; }
    }

    static string passwordStorageLabel(PasswordStorage storage) => storage switch {
        PasswordStorage.Hashed => "Hashed",
        PasswordStorage.Encrypted => "Encrypted",
        _ => "Plain text",
    };
    // a key that changes when the password does and tells nothing of it: a few bytes of the SHA-256 of its salted form
    static string passwordKey(PasswordValue password) {
        if (!password.IsSet || password.HasChange) return password.IsSet ? "pw:new" : "";
        var digest = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(PasswordValue.GetStored(password)));
        return "pw:" + Convert.ToHexString(digest, 0, 8);
    }
    static object[]? choices(int[]? values, string[]? names) {
        if (values == null || values.Length == 0) return null;
        return [.. values.Select((v, i) => (object)new { Value = v, Label = names != null && i < names.Length ? names[i] : v.ToString(CultureInfo.InvariantCulture) })];
    }
    static IEnumerable<string> notes(PropertyModel property, NodeTypeModel type) {
        if (property.Id == NodeConstants.NamePropertyId) yield return "name";
        if (property.CodeName == type.NameOfAddressProperty) yield return "address";
        if (property.CodeName == type.NameOfCreatedUtcProperty) yield return "created utc";
        if (property.CodeName == type.NameOfChangedUtcProperty) yield return "changed utc";
        if (property.Indexed) yield return "indexed";
        if (property.UniqueValues) yield return "unique";
        if (property.CultureSensitive) yield return "culture sensitive";
        if (property is StringPropertyModel s) {
            if (s.UniqueValues && s.CaseSensitive) yield return "case-sensitive";
            if (s.Trim) yield return "trimmed";
            if (s.CaseTransform == CaseTransform.ToLowerCase) yield return "lower case";
            if (s.CaseTransform == CaseTransform.ToUpperCase) yield return "upper case";
            if (s.IndexedByWords) yield return "word index";
            if (s.IndexedBySemantic) yield return "semantic index";
        }
        if (property is RelationPropertyModel r && r.Facet) yield return "facet";
    }
    static INodeDataExternal[] related(NodeStore s, Guid propertyId, Guid nodeId) {
        try {
            return s.Datastore.GetRelatedNodesFromPropertyId(propertyId, nodeId, adminContext);
        } catch {
            return []; // one relation the engine cannot resolve must not take the whole form down
        }
    }
    // The type on the other side of a relation property. RelationPropertyModel.NodeTypeOfRelated is
    // not reliable for native relation properties (it names the declaring type), so the relation
    // itself is asked, with the property's direction deciding which end is the other one.
    static NodeTypeModel[] relatedTypes(Datamodel dm, RelationPropertyModel property) {
        if (!dm.Relations.TryGetValue(property.RelationId, out var relation)) {
            return dm.NodeTypes.TryGetValue(property.NodeTypeOfRelated, out var t) ? [t] : [];
        }
        var ids = property.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes;
        return [.. ids.Where(dm.NodeTypes.ContainsKey).Select(id => dm.NodeTypes[id])];
    }
    static string typeName(Datamodel dm, INodeData n) => dm.NodeTypes.TryGetValue(n.NodeType, out var t) ? t.CodeName : n.NodeType.ToString();
    static IEnumerable<object> describe(NodeStore s, Datamodel dm, IEnumerable<Guid> ids) {
        foreach (var id in ids) {
            if (id == Guid.Empty) continue;
            if (s.Datastore.TryGet(id, out var n, adminContext)) {
                yield return new { Id = id, Name = nameTextOf(dm, n), TypeName = typeName(dm, n) };
            } else {
                yield return new { Id = id, Name = id.ToString(), TypeName = (string?)null }; // a reference to a node that is gone
            }
        }
    }
    /// <summary>The concrete types an embedded property accepts: the ones it names, and what inherits them, but none that is abstract.</summary>
    static IEnumerable<NodeTypeModel> innerTypes(Datamodel dm, EmbeddedPropertyModel embedded) {
        return dm.NodeTypes.Values
            .Where(t => t.ModelType is not ModelType.Interface && !t.IsAbstract && embedded.InnerNodeTypes.Any(id => t.ThisAndAllInheritedTypes.ContainsKey(id)))
            .OrderBy(t => t.CodeName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An inner node's own properties as form fields, built by the same code as the node's. What it
    /// cannot edit - a file, another embedded list, a relation - is left out rather than shown dead:
    /// those are addressed through the node that owns the list.
    /// </summary>
    static object[] innerFields(NodeStore s, Datamodel dm, NodeData inner) {
        if (!dm.NodeTypes.TryGetValue(inner.NodeType, out var type)) return [];
        return [.. type.AllProperties.Values
            .Where(p => !p.Internal && p is not (EmbeddedPropertyModel or FilePropertyModel or RelationPropertyModel))
            .OrderBy(p => p.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(p => (object)propertyView(s, dm, type, inner, p))];
    }

    static object[] innerValues(Datamodel dm, INodeData inner, NodePath path) {
        if (!dm.NodeTypes.TryGetValue(inner.NodeType, out var type)) return [];
        return [.. type.AllProperties.Values
            .Where(p => !p.Internal)
            .OrderBy(p => p.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(p => {
                var has = inner.TryGetValue(p.Id, out var v);
                return (object)new {
                    p.CodeName,
                    Value = has ? truncate(display(p, v), summaryValueLength) : "",
                    File = v is FileValue file && !file.IsEmpty ? fileView(file, path.CreatePropertyPath(p.Id)) : null,
                };
            })];
    }

    /// <summary>
    /// A file value as the form shows it. Beyond what the file is, it carries the property path it
    /// sits at: that is what the media route reads the bytes back from, and it addresses a file on an
    /// inner node exactly as it addresses one on the node itself. The version is the file's own hash,
    /// so replacing a file changes every preview url of it and no browser serves the old picture.
    /// </summary>
    static object fileView(FileValue file, PropertyPath path) => new {
        file.Name,
        file.Size,
        file.ContentType,
        file.Width,
        file.Height,
        file.FileId,
        file.StorageId,
        FileType = file.FileType.ToString(),
        Format = file.Format.ToString(),
        Path = path.ToUrlString(),
        Version = file.Hash.Length > 8 ? file.Hash[..8] : file.Hash,
    };

    // ---- uploading into a file property ----

    /// <summary>
    /// Where an upload for a file property is staged, and what the staging storage can do.
    ///
    /// The bytes do not go to the file store a slice at a time - a file store takes a whole stream and
    /// hashes it. So an upload is staged the way every other upload in this UI is staged: appended
    /// slice by slice to a temp file through ui/upload-part, and only once all of it is there handed
    /// to the store as one stream (query.fileCommit). That is what makes the progress honest, the
    /// transfer resumable, and a cancelled upload leave nothing behind.
    ///
    /// Staging happens in the database's own storage, which is the one provider a database is certain
    /// to have; the temp file lives under the same upload folder the files section uses and is deleted
    /// whether the commit succeeds or not.
    /// </summary>
    object fileTarget(FileTargetPayload p) {
        var s = store(p.StoreId);
        if (!s.Datastore.Datamodel.Properties.TryGetValue(p.PropertyId, out var property) || property is not FilePropertyModel) {
            throw new Exception("Property is not a file. ");
        }
        var io = _server.GetIO(stagingIoId(p.StoreId));
        return new {
            IoId = stagingIoId(p.StoreId),
            // Whether a slice lost mid-flight can be repaired in place. A provider that can shorten a
            // file puts the temp file back to where the client believes it is and the same slice is
            // sent again; one that cannot (append-only blob storage) has to drop the temp file, so a
            // broken connection costs the whole upload rather than one slice. Both slice, and both
            // report progress - this only says what a failure costs, and the form says so too.
            Resumable = io.CanTruncate,
        };
    }

    /// <summary>
    /// Hands a fully staged upload to the file store and puts the resulting value on the property.
    /// The temp file goes either way: a commit that cannot be made must not leave one behind.
    /// </summary>
    async Task<object> fileCommit(FileCommitPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!dm.Properties.TryGetValue(p.PropertyId, out var property) || property is not FilePropertyModel) {
            throw new Exception("Property is not a file. ");
        }
        if (property.Internal) throw new Exception("Property " + property.CodeName + " is maintained by the database. ");
        var ctx = contextOf(s, p.Id, p.RevisionId);
        if (!s.Datastore.TryGet(p.Id, out var n, ctx)) throw new Exception("Node not found. ");
        if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type) || !type.AllProperties.ContainsKey(p.PropertyId)) {
            throw new Exception("The node has no property with id " + p.PropertyId + ". ");
        }
        var io = _server.GetIO(stagingIoId(p.StoreId));
        var temp = UIFileTransfer.UploadTempKey(p.UploadId);
        try {
            var staged = io.GetFileSizeOrZeroIfUnknown(temp);
            if (staged != p.Size) throw new Exception($"The upload holds {staged.To1000N()} bytes, {p.Size.To1000N()} were expected. ");
            var fileValue = await writerOf(s, ctx).FileUploadAsync(p.Id, p.PropertyId, io, temp, fileNameOf(p.FileName));
            return fileView(fileValue, new PropertyPath(p.Id, p.PropertyId));
        } finally {
            try { io.DeleteFileIfItExists(temp); } catch { } // the bytes are in the store by now
        }
    }

    /// <summary>
    /// Takes the file off the property and deletes it from the file store.
    ///
    /// Unlike replacing one - which leaves the old file behind for the storage page's redundant-file
    /// sweep to find - this deletes the bytes, because there is nothing left pointing at them and
    /// nobody asked for the file to be kept. The form asks before calling it.
    /// </summary>
    async Task<object> fileClear(FileClearPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!dm.Properties.TryGetValue(p.PropertyId, out var property) || property is not FilePropertyModel) {
            throw new Exception("Property is not a file. ");
        }
        if (property.Internal) throw new Exception("Property " + property.CodeName + " is maintained by the database. ");
        var ctx = contextOf(s, p.Id, p.RevisionId);
        if (!s.Datastore.TryGet(p.Id, out var n, ctx)) throw new Exception("Node not found. ");
        if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type) || !type.AllProperties.ContainsKey(p.PropertyId)) {
            throw new Exception("The node has no property with id " + p.PropertyId + ". ");
        }
        await writerOf(s, ctx).FileDeleteAsync(p.Id, p.PropertyId);
        return new { Cleared = true };
    }

    /// <summary>The storage an upload is staged in: the database's own, which every database has.</summary>
    Guid stagingIoId(Guid storeId) {
        var settings = settingsOf(storeId) ?? throw new Exception("Database not found. ");
        return settings.IoDatabase ?? throw new Exception("This database has no storage configured to stage an upload in. ");
    }

    /// <summary>
    /// The name the file is stored under. It is display text and the extension the store reads the
    /// format from - never a path - so anything that looks like one is cut down to its last segment.
    /// </summary>
    static string fileNameOf(string? name) {
        var last = (name ?? string.Empty).Split('/', '\\')[^1].Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) last = last.Replace(c, '_');
        return last.Length == 0 ? "file" : last;
    }

    // ---- saving the form ----

    async Task<object> save(SavePayload p) => await saveNodes(p.StoreId, [p.Id], p.Values, p.Relations, p.RevisionId);

    /// <summary>
    /// The same fields written to several nodes at once: what the form does when it has a selection
    /// open. One transaction for all of them, so a value one of the nodes cannot take leaves every
    /// node as it was. Each node is checked for the property by its own type - the form only offers
    /// the properties every selected node has, but it is the type that decides.
    /// </summary>
    async Task<object> saveMany(SaveManyPayload p) {
        var ints = intIdsOf(p.IntIds);
        // a selection held as internal ids is written the way a whole query is: the same value to the
        // whole set in one action, rather than a node at a time (see saveByIds)
        if (ints.Length > 0) return await saveByIds(p.StoreId, ints, p.Values, p.Relations);
        return await saveNodes(p.StoreId, (p.Ids ?? []).Distinct().ToArray(), p.Values, p.Relations);
    }

    async Task<object> saveNodes(Guid storeId, Guid[] ids, Dictionary<string, JsonElement>? values, Dictionary<string, Guid[]>? relations, Guid? revisionId = null) {
        var s = store(storeId);
        var dm = s.Datastore.Datamodel;
        // a revision is one node's: the form names one only with a single node open
        var ctx = ids.Length == 1 ? contextOf(s, ids[0], revisionId) : adminContext;
        var transaction = writerOf(s, ctx).CreateTransaction();
        var changed = 0;
        foreach (var id in ids) {
            if (!s.Datastore.TryGet(id, out var n, ctx)) throw new Exception("Node not found. ");
            if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type)) throw new Exception("The node has a type that is not in the current data model. ");
            foreach (var pair in values ?? []) {
                var property = editableProperty(type, pair.Key);
                if (property is RelationPropertyModel) throw new Exception("Relations are saved through \"relations\", not \"values\". ");
                if (pair.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) {
                    transaction.ResetProperty(id, property.Id);
                } else {
                    transaction.UpdateProperty(id, property.Id, parse(property, pair.Value));
                }
                changed++;
            }
            foreach (var pair in relations ?? []) {
                var property = editableProperty(type, pair.Key);
                if (property is not RelationPropertyModel) throw new Exception("Property " + property.CodeName + " is not a relation. ");
                changed += relate(s, transaction, id, property.Id, pair.Value ?? []);
            }
        }
        if (changed == 0) return new { Changed = 0 };
        await transaction.ExecuteAsync();
        return new { Changed = changed };
    }
    static PropertyModel editableProperty(NodeTypeModel type, string key) {
        if (!Guid.TryParse(key, out var propertyId)) throw new Exception("Not a property id: " + key + ". ");
        if (!type.AllProperties.TryGetValue(propertyId, out var property)) throw new Exception(type.CodeName + " has no property with id " + key + ". ");
        if (property.Internal) throw new Exception("Property " + property.CodeName + " is maintained by the database. ");
        return property;
    }

    // Only the difference is written: the links the form no longer has are removed and the new ones
    // added, so saving a form that did not touch a relation leaves no trace in the log at all.
    static int relate(NodeStore s, Transaction transaction, Guid nodeId, Guid propertyId, Guid[] wanted) {
        var current = related(s, propertyId, nodeId).Select(r => r.Id).ToHashSet();
        var target = wanted.Where(id => id != Guid.Empty).ToHashSet();
        var changed = 0;
        foreach (var id in current) {
            if (target.Contains(id)) continue;
            transaction.ClearRelation(nodeId, propertyId, id);
            changed++;
        }
        foreach (var id in target) {
            if (current.Contains(id)) continue;
            if (!s.Datastore.Exists(id, adminContext)) throw new Exception("There is no node with id " + id + ". ");
            transaction.AddRelation(nodeId, propertyId, id);
            changed++;
        }
        return changed;
    }

    // ---- making nodes ----

    /// <summary>
    /// The CLR type behind a node type, or null when there is none. An interface model resolves to the
    /// interface: the mapper makes the implementation it generated at start up. A runtime type the
    /// application has no class for resolves to the class the store generated for it.
    /// </summary>
    static Type? findClrType(NodeStore s, NodeTypeModel type) {
        if (string.IsNullOrEmpty(type.FullName)) return null;
        foreach (var assembly in s.Datastore.Datamodel.Assemblies) {
            var clr = assembly.GetType(type.FullName, false, false);
            if (clr != null) return clr;
        }
        return s.Mapper.TryGetNodeType(type.Id, out var generated) ? generated : null;
    }

    /// <summary>
    /// A new node of a type, written at once with nothing but its defaults. The form that opens on it
    /// is then editing a real node rather than a draft this page would have to hold half-saved, and
    /// the same call is what a picker uses to make the node it is about to point at.
    /// </summary>
    async Task<object> create(CreatePayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!dm.NodeTypes.TryGetValue(p.TypeId, out var type)) throw new Exception("No node type with id " + p.TypeId + " in the data model. ");
        if (p.TypeId == NodeConstants.BaseNodeTypeId) throw new Exception("Pick a type: the base type stands for every node at once. ");
        // a type another type replaces (NodeTypeModel.ReplaceType) is made as that one
        if (dm.NodeTypes.TryGetValue(dm.ReplacementOf(type.Id), out var replacement)) type = replacement;
        if (type.IsInnerNode) throw new Exception(type.CodeName + " is an embedded type: it only exists inside another node's property. ");
        if (type.IsAbstract) throw new Exception(type.CodeName + " is abstract: no node is of the type itself. Pick one of the types inheriting from it. ");
        var clr = findClrType(s, type) ?? throw new Exception("The type " + type.FullName + " is in the data model, but no assembly loaded here implements it. ");
        var node = newNode(s, clr);
        var transaction = s.CreateTransaction();
        transaction.Insert(node, out var id);
        await transaction.ExecuteAsync();
        // as a node reference, so a picker that made this node can show it without reading it back
        return new { Id = id, Name = s.Datastore.TryGet(id, out var written, adminContext) ? nameTextOf(dm, written) : type.CodeName, TypeName = type.CodeName };
    }

    /// <summary>
    /// Deletes a node. Nothing is asked here - the form asks before it calls - but the node has to
    /// exist, so deleting one twice says so rather than reporting a success nothing did.
    /// </summary>
    async Task<object> delete_(NodePayload p) {
        var s = store(p.StoreId);
        if (!s.Datastore.Exists(p.Id, adminContext)) throw new Exception("There is no node with id " + p.Id + ". ");
        var transaction = s.CreateTransaction();
        transaction.Delete(p.Id);
        await transaction.ExecuteAsync();
        return new { Deleted = true };
    }

    /// <summary>
    /// Deletes a selection of nodes in one transaction: all of them go, or - if one of them is
    /// already gone - none do, and the form is told which, so it can read the selection again.
    /// </summary>
    async Task<object> deleteMany(NodesPayload p) {
        var s = store(p.StoreId);
        var ints = intIdsOf(p.IntIds);
        if (ints.Length > 0) {
            var byInt = s.CreateTransaction();
            byInt.Delete(ints);
            await byInt.ExecuteAsync();
            return new { Deleted = ints.Length };
        }
        var ids = (p.Ids ?? []).Distinct().ToArray();
        foreach (var id in ids) if (!s.Datastore.Exists(id, adminContext)) throw new Exception("There is no node with id " + id + ". ");
        if (ids.Length == 0) return new { Deleted = 0 };
        var transaction = s.CreateTransaction();
        foreach (var id in ids) transaction.Delete(id);
        await transaction.ExecuteAsync();
        return new { Deleted = ids.Length };
    }

    /// <summary>
    /// An empty instance. NewObjectFromType has non-generic overloads as well, so the generic one has
    /// to be picked by hand; it is the one that returns the generated implementation of an interface.
    /// </summary>
    static object newNode(NodeStore s, Type clr) {
        var method = typeof(NodeMapper).GetMethods()
            .First(m => m.Name == nameof(NodeMapper.NewObjectFromType) && m.IsGenericMethodDefinition)
            .MakeGenericMethod(clr);
        try {
            return method.Invoke(s.Mapper, [null])!;
        } catch (System.Reflection.TargetInvocationException err) {
            throw new Exception("Could not make a " + clr.Name + ": " + (err.InnerException?.Message ?? err.Message), err);
        }
    }

    /// <summary>
    /// Writes the whole inner node list of an embedded property. Adding, removing, editing and
    /// reordering are all the same write: the map is a document inside the node and is replaced as
    /// one, so the form sends the list it wants and this builds it. An inner node keeps its id when
    /// the form sends one, which is what makes an edit an edit rather than a delete and an insert.
    /// </summary>
    async Task<object> saveEmbedded(SaveEmbeddedPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var ctx = contextOf(s, p.Id, p.RevisionId);
        if (!s.Datastore.TryGet(p.Id, out var n, ctx)) throw new Exception("Node not found. ");
        if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type)) throw new Exception("The node has a type that is not in the current data model. ");
        if (editableProperty(type, p.PropertyId.ToString()) is not EmbeddedPropertyModel embedded)
            throw new Exception("Property " + p.PropertyId + " is not an embedded property. ");
        embedded.GetKeyTypeOfPropertyIfPossible(dm); // the map cannot be built before the key type is known
        var nowUtc = DateTime.UtcNow;
        var nodes = new List<NodeData>();
        foreach (var wanted in p.Nodes ?? []) {
            if (!dm.NodeTypes.TryGetValue(wanted.TypeId, out var innerType)) throw new Exception("No node type with id " + wanted.TypeId + " in the data model. ");
            // the property names the types it embeds; a type inheriting one of them is one of them
            if (!embedded.InnerNodeTypes.Any(id => innerType.ThisAndAllInheritedTypes.ContainsKey(id)))
                throw new Exception(innerType.CodeName + " cannot be embedded in " + embedded.CodeName + ". ");
            var values = new Properties<object>(innerType.AllProperties.Count);
            foreach (var property in innerType.AllProperties.Values) {
                if (property.Internal) continue;
                if (property is EmbeddedPropertyModel or FilePropertyModel or RelationPropertyModel) continue; // not editable in this form
                object? value = null;
                if (wanted.Values != null && wanted.Values.TryGetValue(property.Id.ToString(), out var json) && json.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                    value = parse(property, json);
                value ??= innerType.GetDefaultValue(property);
                if (value != null) values.Add(property.Id, value);
            }
            nodes.Add(new NodeData(wanted.Id is Guid g && g != Guid.Empty ? g : Guid.NewGuid(), 0, wanted.TypeId, nowUtc, nowUtc, values, null));
        }
        var map = embedded.CreateInnerNodeDataMap(new PropertyPath(p.Id, embedded.Id), nodes);
        map.ValidateUniqueKeys();
        var transaction = writerOf(s, ctx).CreateTransaction();
        transaction.UpdateProperty(p.Id, embedded.Id, map);
        await transaction.ExecuteAsync();
        return new { Count = nodes.Count };
    }

    /// <summary>
    /// The value a form field posted, as the property's own type. Anything unparsable is an error
    /// rather than a silent default: the store's own coercion would turn a mistyped id into
    /// Guid.Empty and a mistyped number into 0, and the save would look like it worked.
    /// </summary>
    static object parse(PropertyModel property, JsonElement e) {
        switch (property) {
            case BooleanPropertyModel:
                return e.ValueKind switch {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String when bool.TryParse(e.GetString(), out var b) => b,
                    _ => throw bad(property, e),
                };
            case IntegerPropertyModel:
                return number<int>(property, e, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null);
            case LongPropertyModel:
                return number<long>(property, e, s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null);
            case DoublePropertyModel:
                return number<double>(property, e, s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case FloatPropertyModel:
                return number<float>(property, e, s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case DecimalPropertyModel:
                return number<decimal>(property, e, s => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case StringPropertyModel:
                return e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.ToString();
            case StringArrayPropertyModel:
                return array(property, e).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToArray();
            case EnumArrayPropertyModel:
                return array(property, e).Select(x => (int)number<int>(property, x, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null)).ToArray();
            case ReferencesPropertyModel or GuidArrayPropertyModel:
                return array(property, e).Select(x => guid(property, x)).Where(g => g != Guid.Empty).ToArray();
            case ReferencePropertyModel or GuidPropertyModel:
                return guid(property, e);
            case DateTimePropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return default(DateTime);
                    // a value without a zone is read as UTC: the store keeps UTC and the form says so
                    if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt)) throw bad(property, e);
                    return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                }
            case DateTimeOffsetPropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return default(DateTimeOffset);
                    if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto)) throw bad(property, e);
                    return dto;
                }
            case TimeSpanPropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return TimeSpan.Zero;
                    if (!TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var ts)) throw bad(property, e);
                    return ts;
                }
            case PasswordPropertyModel: {
                    // { set, storage } sets a password, { clear: true } takes it away, anything else leaves it as it is.
                    // The message never quotes what was posted, which may be the password.
                    if (e.ValueKind != JsonValueKind.Object) return PasswordValue.Empty;
                    try {
                        return JsonSerializer.Deserialize<PasswordValue>(e.GetRawText()) ?? PasswordValue.Empty;
                    } catch (JsonException ex) {
                        throw new Exception(property.CodeName + " takes { set, storage } to set a password or { clear: true } to remove it. " + ex.Message);
                    }
                }
            case GeoCoordinatePropertyModel: {
                    if (e.ValueKind == JsonValueKind.Object) {
                        if (e.TryGetProperty("latitude", out var lat) && e.TryGetProperty("longitude", out var lon)
                            && lat.ValueKind == JsonValueKind.Number && lon.ValueKind == JsonValueKind.Number) {
                            return new GeoCoordinate(lat.GetDouble(), lon.GetDouble());
                        }
                        throw bad(property, e);
                    }
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return GeoCoordinate.Empty;
                    if (!GeoCoordinate.TryParse(s, out var geo)) throw bad(property, e);
                    return geo;
                }
            default:
                throw new Exception("Property " + property.CodeName + " (" + property.PropertyType + ") cannot be edited here. ");
        }
    }
    static object number<T>(PropertyModel property, JsonElement e, Func<string, T?> tryParse) where T : struct {
        var s = e.ValueKind switch {
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.String => e.GetString(),
            _ => throw bad(property, e),
        };
        if (string.IsNullOrWhiteSpace(s)) return default(T);
        return tryParse(s) ?? throw bad(property, e);
    }
    static string? text(PropertyModel property, JsonElement e) => e.ValueKind switch {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.Number => e.GetRawText(),
        _ => throw bad(property, e),
    };
    static Guid guid(PropertyModel property, JsonElement e) {
        var s = text(property, e);
        if (string.IsNullOrWhiteSpace(s)) return Guid.Empty;
        return Guid.TryParse(s, out var g) ? g : throw bad(property, e);
    }
    static IEnumerable<JsonElement> array(PropertyModel property, JsonElement e) {
        if (e.ValueKind != JsonValueKind.Array) throw bad(property, e);
        return e.EnumerateArray();
    }
    static Exception bad(PropertyModel property, JsonElement e)
        => new("\"" + e + "\" is not a valid value for " + property.CodeName + " (" + property.PropertyType + "). ");

    // ---- picking a node to relate or refer to ----

    /// <summary>
    /// The nodes a free-text search finds anywhere in the database, for the global search box: the
    /// base type, so every type at once, by the same prefix search the query page runs.
    ///
    /// It answers with nothing rather than throwing when the database cannot be searched - closed,
    /// opening, no text index - because this runs on every keystroke beside results that have
    /// nothing to do with nodes, and the box must not turn into an error message while someone types.
    /// </summary>
    internal object[] QuickNodeSearch(Guid storeId, string text, int take) {
        if (string.IsNullOrWhiteSpace(text)) return [];
        try {
            var s = store(storeId);
            var dm = s.Datastore.Datamodel;
            var q = s.QueryType(NodeConstants.BaseNodeTypeId, adminContext).WhereSearch(applyMatch(text, null));
            if (s.Datastore.Query(paged(q, 0, take), [], adminContext) is not IStoreNodeDataCollection nodes) return [];
            return [.. nodes.NodeValues.Select(n => (object)new {
                n.Id,
                Name = nameTextOf(dm, n),
                TypeName = typeName(dm, n),
                TypeId = n.NodeType,
                Icon = dm.NodeTypes.TryGetValue(n.NodeType, out var type) ? dm.GetIcon(type) : null,
            })];
        } catch {
            return [];
        }
    }

    /// <summary>
    /// The nodes of the types given (any type, with none) that a text finds, for whoever is to choose one: by the
    /// node's id, by its name, and by its text. Names first, those that begin with the text before the others: the
    /// text index holds no users, groups, sites or languages, and nothing at all where a database has none, so the
    /// names are what finds them. Without a text, the first nodes there are, by name where they are few.
    /// </summary>
    object lookup(LookupPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var take = Math.Clamp(p.Take <= 0 ? 20 : p.Take, 1, maxLookupResults);
        var typeIds = (p.TypeIds ?? []).Where(dm.NodeTypes.ContainsKey).ToArray();
        if (typeIds.Length == 0) {
            if (p.TypeIds is { Length: > 0 }) return Array.Empty<object>(); // types of a draft alone: no node is of them yet
            typeIds = [NodeConstants.BaseNodeTypeId];
        }
        var text = p.Text?.Trim() ?? "";
        var found = new List<object>();
        var seen = new HashSet<Guid>();
        void add(INodeData n) {
            if (found.Count < take && seen.Add(n.Id)) found.Add(RefView(s, dm, n)); // the same node can match in more than one way
        }
        bool isOfTypes(INodeData n) => dm.NodeTypes.TryGetValue(n.NodeType, out var t) && typeIds.Any(t.ThisAndAllInheritedTypes.ContainsKey);
        if (Guid.TryParse(text, out var id)) {
            if (s.Datastore.TryGet(id, out var one, adminContext) && isOfTypes(one)) add(one);
            return found; // nobody pastes an id to find the nodes whose text holds it
        }
        if (int.TryParse(text.TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var intId)
            && s.Datastore.TryGetGuid(intId, out var guid, adminContext) && s.Datastore.TryGet(guid, out var numbered, adminContext) && isOfTypes(numbered)) add(numbered);
        foreach (var n in typeIds.SelectMany(typeId => named(s, dm, typeId, text, take)).OrderBy(n => startsWith(n, text) ? 0 : 1)) add(n);
        foreach (var typeId in typeIds) {
            if (found.Count >= take) break;
            var q = s.QueryType(typeId, adminContext);
            if (text.Length > 0) q = q.WhereSearch(applyMatch(text, null));
            if (s.Datastore.Query(paged(q, 0, take), [], adminContext) is not IStoreNodeDataCollection nodes) continue;
            foreach (var n in nodes.NodeValues) add(n);
        }
        return found;
    }
    static bool startsWith(INodeData n, string text) => text.Length > 0 && NodeName.Of(n)?.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) == true;

    /// <summary>
    /// The nodes of a type whose names hold the text. Of a type with few nodes the names are read, and every word
    /// looked for in any case. Of one with many the index answers, which compares letters as they are: the text as
    /// typed, and in the cases names are mostly written in. Nothing without a text for a type with many nodes.
    /// </summary>
    static IEnumerable<INodeData> named(NodeStore s, Datamodel dm, Guid typeId, string text, int take) {
        // every type with a name shares the one property, so among all nodes they are the type that declares it
        if (typeId == NodeConstants.BaseNodeTypeId && dm.Properties.TryGetValue(NodeConstants.NamePropertyId, out var name)) typeId = name.NodeType;
        if (!dm.NodeTypes.TryGetValue(typeId, out var type) || !type.HasName) return [];
        var q = s.QueryType(typeId, adminContext);
        if (q.Count() <= maxNamesRead) {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return read(paged(q, 0, maxNamesRead), [])
                .Select(n => (Node: n, Name: NodeName.Of(n) ?? ""))
                .Where(n => words.All(w => n.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(n => n.Node);
        }
        if (text.Length == 0) return [];
        var property = type.AllProperties[NodeConstants.NamePropertyId].CodeName;
        string[] forms = [text, text.ToLowerInvariant(), text.ToUpperInvariant(), char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant(),
            CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant())];
        return forms.Distinct().SelectMany(form => read(paged(q, 0, take, ".Where(n => n." + property + ".Contains(@Text))"), [new Parameter("@Text", form)]));

        IEnumerable<INodeData> read(string query, Parameter[] parameters) =>
            s.Datastore.Query(query, parameters, adminContext) is IStoreNodeDataCollection nodes ? nodes.NodeValues : [];
    }

    /// <summary>The nodes of the ids given, as a lookup answers them, for showing a setting that holds an id by its name. An id no node has is left out.</summary>
    object refs(NodesPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var list = new List<object>();
        foreach (var id in (p.Ids ?? []).Distinct().Take(maxNamesRead)) {
            if (s.Datastore.TryGet(id, out var n, adminContext)) list.Add(RefView(s, dm, n));
        }
        return list;
    }

    internal static object RefView(NodeStore s, Datamodel dm, INodeData n) => new {
        n.Id,
        Name = nameTextOf(dm, n),
        TypeName = typeName(dm, n),
        TypeId = n.NodeType,
        Icon = dm.NodeTypes.TryGetValue(n.NodeType, out var type) ? dm.GetIcon(type) : null,
        Path = pathOf(s, dm, n),
    };

    /// <summary>
    /// The names of the nodes above one, from the top, which tell two of one name apart: up the first tree its type is
    /// in, a tree being a one-to-many relation that refuses loops, as a page's is. Empty for a node in none.
    /// </summary>
    static string[] pathOf(NodeStore s, Datamodel dm, INodeData n) {
        var path = new List<string>();
        while (path.Count < maxPathLevels && dm.NodeTypes.TryGetValue(n.NodeType, out var type)) {
            var up = type.AllProperties.Values.OfType<RelationPropertyModel>().FirstOrDefault(p => !p.IsMany && dm.Relations.TryGetValue(p.RelationId, out var r)
                && r.RelationType == RelationType.OneToMany && r.DisallowCircularReferences);
            if (up == null || !s.Datastore.TryGetRelatedNodeFromPropertyId(up.Id, n.Id, out var parent, adminContext)) break;
            path.Insert(0, nameTextOf(dm, parent));
            n = parent;
        }
        return [.. path];
    }

    // ---- values on the wire ----

    /// <summary>
    /// A facet bucket value, in a form that survives the round trip back as a selection. Dates and
    /// times travel as ticks and numbers in the invariant culture, because a selection is put back
    /// into the query string as text and matched against the bucket it came from
    /// (Facets.SetSelected), which a locale formatted value would miss.
    /// </summary>
    static string? wire(object? v) => v switch {
        null => null,
        INodeData n => n.Id.ToString(),
        bool b => b ? "true" : "false",
        DateTime dt => dt.Ticks.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcTicks.ToString(CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture), // not ticks: the coercion back only reads the "c" format
        Enum e => Convert.ToInt32(e).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        string s => s,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    /// <summary>A value as a person reads it, formatted for the property rather than for the server's culture.</summary>
    internal static string display(PropertyModel? property, object? v) {
        switch (v) {
            case null: return "";
            case string s: return s;
            case bool b: return b ? "Yes" : "No";
            case DateTime dt: return dt == default ? "" : dt.ToString(dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            case DateTimeOffset dto: return dto == default ? "" : dto.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            case TimeSpan ts: return ts.ToString("c", CultureInfo.InvariantCulture);
            case Guid g: return g == Guid.Empty ? "" : g.ToString();
            case INodeData n: return NodeName.Of(n) ?? n.Id.ToString();
            case FileValue file: return file.IsEmpty ? "" : file.Name;
            case PasswordValue password: return password.IsSet ? password.ToString() : ""; // never the password nor its stored form
            case GeoCoordinate geo: return geo.IsEmpty ? "" : geo.ToString();
            case IInnerNodeDataMap map: return map.Count == 0 ? "" : map.Count + " items";
            case byte[] bytes: return bytes.Length.To1000N() + " bytes";
            case float[] vector: return vector.Length.To1000N() + " dimensions";
            case string[] strings: return string.Join(", ", strings);
            case Guid[] guids: return string.Join(", ", guids);
            case int[] ints when property is EnumArrayPropertyModel enums: return string.Join(", ", ints.Select(i => enumName(enums.LegalValues, enums.LegalValueNames, i)));
            case int[] ints: return string.Join(", ", ints);
            case int i when property is IntegerPropertyModel integer && (integer.IsEnum || integer.LegalValues != null):
                return enumName(integer.LegalValues, integer.LegalValueNames, i);
            case double d: return d.ToString("0.######", CultureInfo.InvariantCulture);
            case float f: return f.ToString("0.######", CultureInfo.InvariantCulture);
            case decimal dec: return dec.ToString("0.######", CultureInfo.InvariantCulture);
            case IFormattable formattable: return formattable.ToString(null, CultureInfo.InvariantCulture);
            default: return v.ToString() ?? "";
        }
    }
    static string enumName(int[]? values, string[]? names, int value) {
        if (values != null && names != null) {
            for (var i = 0; i < values.Length && i < names.Length; i++) if (values[i] == value) return names[i];
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }

    // ---- the pivot view: the same search, summarized as groups x measures ----

    /// <summary>
    /// The properties of a type the pivot builder can offer, with what each can do: group (the facet
    /// rules - indexed and not opted out, relations opted in), aggregate (an indexed scalar: distinct
    /// count), and sum/average (a numeric one). Dates are marked so the builder can offer calendar
    /// intervals for them.
    /// </summary>
    object pivotModel(PivotModelPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var type = dm.NodeTypes[typeId];
        IEnumerable<NodeTypeModel> types = p.PropertyScope == "type" ? [type] : dm.NodeTypes.Values.Where(t => t.ThisAndAllInheritedTypes.ContainsKey(typeId));
        var properties = types.SelectMany(t => t.AllProperties.Values).DistinctBy(property => property.Id)
            // The one internal property worth offering: the combined free-text index, which is where
            // the words of a node actually are whenever the model indexes its text per node type
            // rather than per property (Node(TextIndex = true), which is the usual way round). It is
            // what WhereSearch reads, so a cloud of it is a cloud of what the search box searches -
            // and it is no use for anything else here, being unindexed as a value.
            .Where(property => !property.Internal || property.Id == NodeConstants.SystemTextIndexPropertyId)
            .Select(property => {
                // text whose words this database can count: what the word cloud reads. Not a model
                // question alone - the property has to be indexed by words AND its index has to be
                // one that can list them, which only some engines can (see IDataStore.CanCountWords)
                var words = property is StringPropertyModel { IndexedByWords: true } && s.Datastore.CanCountWords(property.Id, adminContext);
                return new {
                    Id = property.Id,
                    Name = property.Id == NodeConstants.SystemTextIndexPropertyId ? "All text" : property.CodeName,
                    Type = property.PropertyType.ToString(),
                    Groupable = isGroupable(property),
                    Aggregatable = isAggregatable(property),
                    Numeric = isNumeric(property),
                    IsDate = property.PropertyType is PropertyType.DateTime or PropertyType.DateTimeOffset,
                    // a position: what the map view puts the nodes on the world by. It can neither group
                    // nor aggregate - a coordinate has no buckets and no sum - so it is listed on its own
                    Geo = property.PropertyType is PropertyType.GeoCoordinate,
                    Words = words,
                    // and about how long counting them would take, with the budget the cloud command
                    // counts under: the page counts a cheap index as soon as the view opens, and puts a
                    // button in front of one that would take a while (see WordCloudView)
                    WordsCostMs = words ? s.Datastore.EstimateWordCountDuration(property.Id, new WordCountOptions { MaxPostingsEvaluated = maxCloudPostings }, adminContext).TotalMilliseconds : 0d,
                    DeclaredBy = property.Id == NodeConstants.SystemTextIndexPropertyId ? null
                        : property.NodeType == typeId ? null : dm.NodeTypes.TryGetValue(property.NodeType, out var declaring) ? declaring.CodeName : null,
                };
            })
            .Where(property => property.Groupable || property.Aggregatable || property.Geo || property.Words)
            .OrderBy(property => property.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new { TypeId = typeId, TypeName = type.CodeName, Properties = properties };
    }
    // mirrors Property.CanBeFacet in the engine, which is what decides at query time
    internal static bool isGroupable(PropertyModel property) {
        if (property is RelationPropertyModel relation) return relation.Facet;
        if (!property.Indexed || property.NotFacet) return false;
        return property.PropertyType is PropertyType.Boolean or PropertyType.Integer or PropertyType.String or PropertyType.StringArray
            or PropertyType.Double or PropertyType.Float or PropertyType.Decimal or PropertyType.DateTime or PropertyType.DateTimeOffset
            or PropertyType.TimeSpan or PropertyType.Guid or PropertyType.Long or PropertyType.GuidArray or PropertyType.EnumArray
            or PropertyType.Reference or PropertyType.References;
    }
    // mirrors ValueProperty<T>.CanAggregate / IsNumeric
    internal static bool isAggregatable(PropertyModel property) => property.Indexed && property is not RelationPropertyModel && property.PropertyType is
        PropertyType.Boolean or PropertyType.Integer or PropertyType.String or PropertyType.Double or PropertyType.Float or PropertyType.Decimal
        or PropertyType.DateTime or PropertyType.DateTimeOffset or PropertyType.TimeSpan or PropertyType.Guid or PropertyType.Long or PropertyType.Reference;
    internal static bool isNumeric(PropertyModel property) => property.Indexed && property.PropertyType is
        PropertyType.Integer or PropertyType.Long or PropertyType.Double or PropertyType.Float or PropertyType.Decimal;

    /// <summary>
    /// Runs the pivot: the page's search and facet selection as the source, the groups and measures
    /// the builder asked for on top. Built with the typed pivot API on Guid overloads and executed as
    /// a query string against the datastore, like the search, so relation groups arrive as node data
    /// and are named by the engine.
    /// </summary>
    async Task<object> pivot(PivotPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        var q = s.QueryType(typeId, adminContext);
        if (!string.IsNullOrWhiteSpace(p.Text)) q = q.WhereSearch(applyMatch(p.Text, p.Match), p.SemanticRatio, (float?)p.MinimumSimilarity, p.AnyWord);
        var selections = (p.Selections ?? []).Where(sel => dm.Properties.ContainsKey(sel.PropertyId) && sel.Values?.Length > 0).ToArray();
        QueryOfPivot<object, object> pq;
        if (selections.Length == 0) {
            pq = q.Pivot();
        } else { // the selection is the filter; its buckets are neither asked for nor counted
            var fq = q.Facets();
            foreach (var selection in selections) {
                foreach (var value in selection.Values!) {
                    if (value.Value == null) fq = fq.SetFacetMissingValue(selection.PropertyId);
                    else if (value.Value2 == null) fq = fq.SetFacetValue(selection.PropertyId, value.Value);
                    else fq = fq.SetFacetRangeValue(selection.PropertyId, value.Value, value.Value2);
                }
            }
            pq = fq.Pivot();
        }
        pq = addLevels(pq, dm, p.Rows, p.RowOptions, rows: true);
        pq = addLevels(pq, dm, p.Columns, p.ColumnOptions, rows: false);
        // measures get explicit, unique names: the page reads cells by them, and two of a kind
        // (say two counts) must not be an error here
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in p.Measures ?? []) {
            var function = Enum.TryParse<PivotFunction>(m.Function, true, out var f) ? f : PivotFunction.Count;
            if (function != PivotFunction.Count && (m.PropertyId is not Guid propertyId || !dm.Properties.ContainsKey(propertyId))) continue; // half-built measure: skip it, the page is still being edited
            var property = function == PivotFunction.Count ? null : dm.Properties[m.PropertyId!.Value];
            var name = property == null ? "Count" : property.CodeName + "." + function;
            var unique = name;
            for (var i = 2; !names.Add(unique); i++) unique = name + " (" + i + ")";
            pq = function == PivotFunction.Count ? pq.AddCount(unique) : pq.AddMeasure(function, property!.Id, unique);
        }
        pq = pq.SetTotals(rows: true, columns: true, subTotals: p.SubTotals);
        pq = pq.SetLimits(Math.Clamp(p.MaxCells <= 0 ? maxPivotCells : p.MaxCells, 1, maxPivotCells));
        if (p.RowPageSize > 0) pq = pq.SetRowPaging(Math.Max(0, p.RowPage), Math.Min(p.RowPageSize, maxPivotRows));
        var queryString = pq.ToString();

        var sw = Stopwatch.StartNew();
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        sw.Stop();
        if (data is not PivotQueryResultData pivotData) throw new Exception("The query did not return a pivot. ");
        var r = pivotData.Result;
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            Query = queryString,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            r.SourceCount,
            r.Capped,
            Measures = r.Measures.Select(m => (object)new { m.Name, Function = m.Function.ToString(), m.PropertyName }).ToArray(),
            Rows = pivotAxisView(r.Rows),
            Columns = pivotAxisView(r.Columns),
            Cells = r.Cells.Select(pivotCellView).ToArray(),
            RowTotals = r.RowTotals.Select(pivotCellView).ToArray(),
            ColumnTotals = r.ColumnTotals.Select(pivotCellView).ToArray(),
            GrandTotal = pivotCellView(r.GrandTotal),
            RowSubTotals = r.RowSubTotals.Select(pivotSubTotalView).ToArray(),
            ColumnSubTotals = r.ColumnSubTotals.Select(pivotSubTotalView).ToArray(),
        };
    }
    const int maxPivotCells = 20_000; // a browser table; the engine's own default is far above this
    const int maxPivotRows = 1_000;
    static QueryOfPivot<object, object> addLevels(QueryOfPivot<object, object> pq, Datamodel dm, PivotLevelPayload[]? levels, PivotAxisOptionsPayload? options, bool rows) {
        foreach (var level in levels ?? []) {
            if (!dm.Properties.TryGetValue(level.PropertyId, out var property)) continue; // a level whose property is not chosen yet
            var mode = (level.Mode ?? "auto").ToLowerInvariant();
            var isDate = property.PropertyType is PropertyType.DateTime or PropertyType.DateTimeOffset;
            pq = mode switch {
                "values" => rows ? pq.AddRowValues(property.Id) : pq.AddColumnValues(property.Id),
                "ranges" => rows ? pq.AddRowRanges(property.Id) : pq.AddColumnRanges(property.Id),
                _ when isDate && Enum.TryParse<DateInterval>(mode, true, out var interval) && interval != DateInterval.None
                    => rows ? pq.AddRow(property.Id, interval) : pq.AddColumn(property.Id, interval),
                _ => rows ? pq.AddRow(property.Id) : pq.AddColumn(property.Id),
            };
            if (options != null && (options.MaxGroups > 0 || options.SortByMeasure != null || options.OtherGroup || options.IncludeMissing || !options.Descending)) {
                pq = rows
                    ? pq.SetRowOptions(property.Id, options.MaxGroups, 0, options.IncludeMissing, options.SortByMeasure, options.Descending, options.OtherGroup)
                    : pq.SetColumnOptions(property.Id, options.MaxGroups, 0, options.IncludeMissing, options.SortByMeasure, options.Descending, options.OtherGroup);
            }
        }
        return pq;
    }
    static object pivotAxisView(PivotAxisResult axis) => new {
        Levels = axis.Levels.Select(l => (object)new { l.PropertyId, l.CodeName, ValueType = l.ValueType.ToString(), l.IsRange, Interval = l.Interval.ToString() }).ToArray(),
        Groups = axis.Groups.Select(pivotGroupView).ToArray(),
        axis.TotalGroupCount,
        axis.PageIndex,
        axis.PageSize,
    };
    // the group's values travel in the facet selection form (see wire), so a cell can be turned into
    // the selection that shows the nodes behind it
    static object pivotGroupView(PivotGroup g) => new {
        Labels = g.DisplayNames,
        Values = g.Values.Select(wire).ToArray(),
        Values2 = g.Values2.Select(wire).ToArray(),
        g.Count,
        g.IsOther,
        g.Depth,
    };
    static object pivotCellView(PivotCell c) => new { c.Row, c.Column, c.Count, c.Values };
    static object pivotSubTotalView(PivotSubTotal s) => new {
        Group = pivotGroupView(s.Group),
        Cells = s.Cells.Select(c => c == null ? null : pivotCellView(c)).ToArray(),
        Total = pivotCellView(s.Total),
    };

    // ---- the group-by view: the same search, one row per group ----

    /// <summary>
    /// Runs a GroupBy: the page's search and facet selection as the source, one key level per chosen
    /// property (one group per value, a calendar interval, or ranges), the aggregates asked for, the
    /// rows in the keys' natural order or sorted by one measure, and paged. Built with the runtime
    /// GroupBy API - GroupKey and Aggregate - so it is the very code path a dynamic report takes, and
    /// the query string shown is the one such a report would send.
    /// </summary>
    async Task<object> groupBy(GroupByPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        var pageSize = Math.Clamp(p.PageSize <= 0 ? 200 : p.PageSize, 1, maxPivotRows);
        var keys = (p.Keys ?? []).Where(k => dm.Properties.ContainsKey(k.PropertyId)).Select(k => groupKey(dm.Properties[k.PropertyId], k.Mode)).ToArray();
        var keyViews = keys.Select(k => {
            var property = dm.Properties[k.PropertyId];
            return (object)new { k.PropertyId, property.CodeName, ValueType = property.PropertyType.ToString(), k.IsRange, Interval = k.DateInterval.ToString() };
        }).ToArray();
        var measures = (p.Measures ?? [])
            .Select(m => (Function: Enum.TryParse<PivotFunction>(m.Function, true, out var f) ? f : PivotFunction.Count, m.PropertyId))
            .Where(m => m.Function != PivotFunction.Count && m.PropertyId is Guid id && dm.Properties.ContainsKey(id)) // Count is always a column; a half-built measure is skipped
            .Select(m => (m.Function, Property: dm.Properties[m.PropertyId!.Value]))
            .DistinctBy(m => (m.Function, m.Property.Id))
            .ToArray();
        var measureViews = measures.Select(m => (object)new { Name = m.Property.CodeName + "." + m.Function, Function = m.Function.ToString(), PropertyName = m.Property.CodeName }).ToArray();
        var measureNames = measures.Select(m => m.Property.CodeName + "." + m.Function).ToArray();
        if (keys.Length == 0) // nothing chosen yet: an empty table, not an error
            return new { TypeId = typeId, TypeName = nodeType.CodeName, Query = "", DurationMs = 0.0, SourceCount = 0, Keys = keyViews, Measures = measureViews, Rows = Array.Empty<object>(), TotalRows = 0, Page = 0, PageSize = pageSize };

        var q = s.QueryType(typeId, readContext(cancel));
        if (!string.IsNullOrWhiteSpace(p.Text)) q = q.WhereSearch(applyMatch(p.Text, p.Match), p.SemanticRatio, (float?)p.MinimumSimilarity, p.AnyWord);
        var selections = (p.Selections ?? []).Where(sel => dm.Properties.ContainsKey(sel.PropertyId) && sel.Values?.Length > 0).ToArray();
        QueryOfGroups<object, object, object?[]> groups;
        if (selections.Length == 0) {
            groups = q.GroupBy(keys);
        } else { // the selection is the filter; its buckets are neither asked for nor counted
            var fq = q.Facets();
            foreach (var selection in selections) {
                foreach (var value in selection.Values!) {
                    if (value.Value == null) fq = fq.SetFacetMissingValue(selection.PropertyId);
                    else if (value.Value2 == null) fq = fq.SetFacetValue(selection.PropertyId, value.Value);
                    else fq = fq.SetFacetRangeValue(selection.PropertyId, value.Value, value.Value2);
                }
            }
            groups = fq.GroupBy(keys);
        }
        foreach (var m in measures) groups = groups.Aggregate(m.Function, m.Property.Id);
        groups = groups.IncludeMissing(p.IncludeMissing);
        QueryOfGroupRows<NodeGroup<object?[]>> rows = groups;
        if (!string.IsNullOrEmpty(p.SortBy)) {
            if (string.Equals(p.SortBy, "Count", StringComparison.OrdinalIgnoreCase)) {
                rows = p.Descending ? rows.OrderByDescending(g => g.Count) : rows.OrderBy(g => g.Count);
            } else if (measureNames.FirstOrDefault(n => string.Equals(n, p.SortBy, StringComparison.OrdinalIgnoreCase)) is { } name) {
                rows = p.Descending ? rows.OrderByDescending(g => g[name]) : rows.OrderBy(g => g[name]);
            }
        }
        rows = rows.Page(Math.Max(0, p.Page), pageSize);
        var queryString = rows.ToString();
        var sw = Stopwatch.StartNew();
        var result = await rows.ExecuteAsync();
        sw.Stop();
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            Query = queryString,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            result.SourceCount,
            Keys = keyViews,
            Measures = measureViews,
            Rows = result.Select(g => groupRowView(s, g)).ToArray(),
            TotalRows = result.TotalCount,
            Page = result.PageIndex,
            PageSize = pageSize,
        };
    }
    /// <summary>Mode: values (default) | ranges, or a calendar interval (year, quarter, month, week, day, hour) on a date property.</summary>
    static GroupKey groupKey(PropertyModel property, string? mode) {
        var m = (mode ?? "values").ToLowerInvariant();
        var isDate = property.PropertyType is PropertyType.DateTime or PropertyType.DateTimeOffset;
        return m switch {
            "ranges" => GroupKey.Ranges(property.Id),
            _ when isDate && Enum.TryParse<DateInterval>(m, true, out var interval) && interval != DateInterval.None => GroupKey.Interval(property.Id, interval),
            _ => GroupKey.Values(property.Id),
        };
    }
    // the key parts travel in the facet selection form (see wire), so a row can be turned into the
    // selection that shows the nodes behind it; a range or calendar part gives both bounds
    static object groupRowView(NodeStore s, NodeGroup<object?[]> g) => new {
        g.Labels,
        Values = g.Key.Select(v => wire(s, v is GroupRange<object> r ? r.From : v)).ToArray(),
        Values2 = g.Key.Select(v => v is GroupRange<object> r ? wire(s, r.To) : null).ToArray(),
        g.Count,
        g.IsMissing,
        Measures = g.MeasureValues,
    };
    // a GroupBy hands relation keys back as mapped node objects (the typed API's contract); their id is the token
    static string? wire(NodeStore s, object? v) {
        if (v is null or INodeData or string or bool or Enum or IFormattable) return wire(v);
        try { return s.Mapper.GetIdGuid(v).ToString(); } catch { return wire(v); }
    }

    // ---- the visual pivot: every node of the result as a card, placed and coloured by its values ----

    // How many cards one picture may hold. Every card costs six bytes on the wire per property it is
    // grouped by, and a few tens of bytes of GPU memory in the browser, so a million is a picture the
    // browser can still draw; a result larger than that shows its first million and says so.
    const int maxVisualCards = 10_000_000;
    /// <summary>
    /// How many nodes "select all" may take. There is no sensible number of nodes to edit or delete
    /// at once and this is not meant to be one: it is the bound that keeps a query nobody thought
    /// about from turning into an answer of hundreds of megabytes. Twenty bytes a node, so ten
    /// million is two hundred megabytes on the wire, which is already far past reasonable.
    /// </summary>
    const int maxSelectAll = 10_000_000;
    /// <summary>
    /// How many nodes a relation may be written across in one save. Unlike a property, a relation is
    /// written as the difference from what each node already has, so it costs a read per node however
    /// it is asked for; past this the honest answer is to say so rather than to sit there.
    /// </summary>
    const int maxRelationsPerSave = 10_000;
    // How many distinct values one property may colour or stack by. A palette has to keep the colours
    // apart and a bar chart has to keep the bars readable; past this the smaller buckets go unassigned
    // and the page shows them as one "(other)" group.
    const int maxVisualGroups = 500;
    // What a card shows once it is large enough to be read: its name and its picture. Both are asked
    // for by the browser for the cards on screen only, so neither bound is about the size of the result.
    internal const int maxCardsPerLookup = 1000;
    internal const int maxCardImagesPerBatch = 128;
    // The widths a card picture is made at, each twice the one before: the browser asks for the
    // smallest that is at least as wide as the card on its screen and scales the rest itself. A
    // picture is three quarters as high as it is wide - the card's strip for the name takes the rest.
    internal static readonly int[] cardImageLevels = [64, 128, 256, 512, 1024, 2048];
    // Past the largest level a card zoomed into shows tiles: parts of its picture cut out at one of
    // these widths (the browser picks the one at least as wide as its canvas), so the zoom can go on
    // to the pixels of the original without ever making a picture larger than a screen.
    internal static readonly int[] cardTileWidths = [1024, 2048, 4096];
    // how long one picture of a batch is waited for before the browser is told to ask again
    const int cardImageWaitMs = 8000;

    /// <summary>
    /// The result of the page's search as cards: the id of every node in it, in the result's order,
    /// and for each property the picture is grouped by, one group per value (ranges for scalars, the
    /// way the facets do it) with the index of the group each card falls in. Both travel as bytes -
    /// int32 ids and uint16 group indexes - because at a hundred thousand cards and up the size of the
    /// answer is the time the picture takes to appear. The groups are made by the query itself - a
    /// Buckets() clause on the search, answered from the indexes inside the store's read lock - so no
    /// node is read whatever the size of the result.
    /// </summary>
    Task<object> visual(VisualPayload p, CancellationToken cancel = default) => VisualOf(store(p.StoreId), p, readContext(cancel), maxVisualCards);

    /// <summary>
    /// The picture's answer for a search, read in the given context and holding at most `maxCards` cards: what the
    /// admin UI asks for (see <see cref="visual"/>), and what an endpoint's facet search asks for with its own
    /// context and ceiling (GraphQL/GraphQLFacetSearch.cs), having kept the payload to what the endpoint exposes.
    /// </summary>
    internal static async Task<object> VisualOf(NodeStore s, VisualPayload p, QueryContext? ctx, int maxCards) {
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        var cards = Math.Clamp(p.MaxCards <= 0 ? maxCards : p.MaxCards, 1, maxCards);
        // the same search as the list, as one page as large as the picture may be, with the grouping
        // and the sort as clauses of the query: a facet selection contributes its filter only, no
        // bucket of it is counted
        var search = new SearchPayload(p.StoreId, p.TypeId, p.Text, p.SemanticRatio, p.MinimumSimilarity, p.Selections, null, 0, cards, Facets: false,
            Match: p.Match, AnyWord: p.AnyWord);
        var queryString = queryFor(s, dm, search, typeId, 0, cards) + ".Buckets()" + bucketClauses(dm, p.Properties) + sortClause(dm, p.SortBy, p.SortDescending);

        var sw = Stopwatch.StartNew();
        var data = await s.Datastore.QueryAsync(queryString, [], ctx);
        if (data is not BucketsQueryResultData buckets) throw new Exception("The query did not return the buckets of a collection of nodes. ");
        var ids = buckets.Ids;
        var position = positionsOf(ids);
        // the order the cards are laid in when a sort property is asked for, as positions into the
        // result (BucketsQueryResultData.Order); nothing without one
        var order = buckets.Order == null ? null : intBytes(buckets.Order);
        var properties = groupsView(dm, buckets.Properties, ids.Length, position);
        sw.Stop();
        var idBytes = intBytes(ids);
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            Total = buckets.TotalCount,
            Count = ids.Length,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Query = queryString,
            Ids = idBytes,
            Order = order,
            Properties = properties,
        };
    }
    /// <summary>
    /// One group per value of each property the query bucketed by, and which group each of the drawn
    /// nodes is in: a uint16 per node per property, indexing the property's groups, 0xFFFF for a node
    /// in none of them. `position` says where in the drawn set an id sits, which is not the same as
    /// where it sits in the result - the map draws only the nodes it has a place for.
    /// </summary>
    static List<object> groupsView(Datamodel dm, PropertyBuckets[] groups, int count, Func<int, int> position) {
        var properties = new List<object>();
        foreach (var group in groups) {
            if (!dm.Properties.TryGetValue(group.PropertyId, out var property)) continue;
            var buckets = group.Buckets;
            // one uint16 per card, little-endian; 0xFFFF is a card in none of the groups sent
            var assignment = new byte[count * 2];
            Array.Fill(assignment, (byte)0xFF);
            var assigned = 0;
            for (var b = 0; b < buckets.Count; b++) {
                foreach (var id in buckets[b].Ids) {
                    var at = position(id);
                    if (at < 0) continue; // a bucket holds every node of the result, drawn or not
                    if (assignment[at * 2] == 0xFF && assignment[at * 2 + 1] == 0xFF) assigned++;
                    assignment[at * 2] = (byte)(b & 0xFF);
                    assignment[at * 2 + 1] = (byte)(b >> 8);
                }
            }
            properties.Add(new {
                PropertyId = property.Id,
                Name = property.CodeName,
                ValueType = property.PropertyType.ToString(),
                IsRange = buckets.Any(b => b.Value.Value2 != null),
                Groups = buckets.Select(b => (object)new {
                    Label = facetValueLabel(property, b.Value),
                    Value = wire(b.Value.Value),
                    Value2 = wire(b.Value.Value2),
                    b.Count,
                }).ToArray(),
                Assignment = assignment,
                Unassigned = count - assigned,
            });
        }
        return properties;
    }
    /// <summary>
    /// The grouping clauses of a picture, chained onto Buckets() or Coordinates(): one Add*Bucket per
    /// property (mode auto | values | ranges, or a calendar interval of a date), the group ceiling the palette can take, and the
    /// missing-value group kept. A property the picker has not settled on yet is left out.
    /// </summary>
    static string bucketClauses(Datamodel dm, VisualLevelPayload[]? levels) {
        var sb = new System.Text.StringBuilder();
        foreach (var level in (levels ?? []).DistinctBy(l => l.PropertyId)) {
            if (!dm.Properties.TryGetValue(level.PropertyId, out var property)) continue;
            var mode = (level.Mode ?? "auto").ToLowerInvariant();
            var method = mode switch { "values" => "AddValueBucket", "ranges" => "AddRangeBucket", _ => "AddBucket" };
            sb.Append('.').Append(method).Append('(').Append(propertyRef(property));
            if (property.PropertyType is PropertyType.DateTime or PropertyType.DateTimeOffset && Enum.TryParse<DateInterval>(mode, true, out var interval) && interval != DateInterval.None)
                sb.Append(", \"").Append(interval).Append('"');
            sb.Append(')');
        }
        sb.Append(".SetBucketOptions(").Append(maxVisualGroups).Append(", true)");
        return sb.ToString();
    }
    /// <summary>
    /// The SortBy clause for the property the cards are laid in the order of, or nothing. Only a
    /// property whose values have an order can be sorted on; the clause sorts by its index, so it
    /// holds under a facet selection too, where the query cannot carry an OrderBy.
    /// </summary>
    static string sortClause(Datamodel dm, Guid? sortBy, bool descending) {
        if (sortBy is not Guid id || !dm.Properties.TryGetValue(id, out var property) || !isSortable(property)) return "";
        return ".SortBy(" + propertyRef(property) + (descending ? ", true)" : ")");
    }
    /// <summary>A property as a query argument: its id, which is what resolves it, with its name behind for anyone reading the query.</summary>
    static string propertyRef(PropertyModel property) => (property.Id + "|" + property.CodeName).ToStringLiteral();
    /// <summary>int32 each, in the platform's byte order, which is little-endian everywhere this runs.</summary>
    static byte[] intBytes(int[] values) {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }
    // where each id sits in the result: a flat array when the ids are dense enough for one, a
    // dictionary otherwise (a result of a few thousand out of millions would waste the array)
    static Func<int, int> positionsOf(int[] ids) {
        if (ids.Length == 0) return _ => -1;
        var max = 0;
        foreach (var id in ids) if (id > max) max = id;
        if (max < 0) return _ => -1;
        if (max <= ids.Length * 8L + 4096) {
            var byId = new int[max + 1];
            Array.Fill(byId, -1);
            for (var i = 0; i < ids.Length; i++) if (ids[i] >= 0) byId[ids[i]] = i;
            return id => id >= 0 && id < byId.Length ? byId[id] : -1;
        }
        var map = new Dictionary<int, int>(ids.Length);
        for (var i = 0; i < ids.Length; i++) map[ids[i]] = i;
        return id => map.TryGetValue(id, out var at) ? at : -1;
    }
    // the cards carry the store's int ids; the form opens on a guid
    object nodeGuid(NodeIntPayload p) => new { Id = store(p.StoreId).Datastore.GetGuid(p.Id) };

    /// <summary>
    /// The guids of a set of nodes by int id, in one round trip: what a rectangle drawn over a
    /// picture selects (see marquee.tsx), resolved together rather than a request per card. There is
    /// no bound on how many are asked for - a rectangle may take the whole of a picture - so both
    /// sides of this travel as BYTES rather than as json: four per id going out, sixteen per guid
    /// coming back, against roughly ten and forty as text. At a million nodes that is the difference
    /// between twenty megabytes and sixty.
    ///
    /// A node the store no longer has is left out, and the answer carries both ids in step, so the
    /// browser can pair them up; it has no other way of knowing which of the ones it asked about are
    /// missing.
    /// </summary>
    object nodeGuids(NodeIntsPayload p) {
        var s = store(p.StoreId);
        var asked = p.Ids ?? [];
        var count = asked.Length / 4;
        var ints = new byte[count * 4];
        var guids = new byte[count * 16];
        var found = 0;
        for (var i = 0; i < count; i++) {
            var id = BinaryPrimitives.ReadInt32LittleEndian(asked.AsSpan(i * 4, 4));
            if (!s.Datastore.TryGetGuid(id, out var guid, adminContext)) continue;
            BinaryPrimitives.WriteInt32LittleEndian(ints.AsSpan(found * 4, 4), id);
            guid.TryWriteBytes(guids.AsSpan(found * 16, 16));
            found++;
        }
        return new {
            Count = found,
            IntIds = found == count ? ints : ints[..(found * 4)],
            Guids = found == count ? guids : guids[..(found * 16)],
        };
    }

    /// <summary>
    /// Every node the query matches, to select the lot of them: the same search the list runs, with
    /// the paging taken off, answering with the int id and the guid of each - the two the browser
    /// needs to mark a card and to open a form.
    ///
    /// It is the search itself rather than a walk of the pages: one query, one pass, and the ids come
    /// back in one array. The facet selection filters as it does everywhere else; no bucket is
    /// counted, since nothing here is going to draw them. Buckets() with no property is how a query
    /// is asked for its ids and nothing else (see the visual pivot, which reads the same shape).
    /// </summary>
    async Task<object> selectAll(SearchPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        // PageSize is how many are wanted - a few hundred for a sample, the lot for everything else
        var take = p.PageSize > 0 ? Math.Min(p.PageSize, maxSelectAll) : maxSelectAll;
        var search = p with { Page = 0, PageSize = take, Facets = false };
        var queryString = queryFor(s, dm, search, typeId, 0, take) + ".Buckets()";
        var sw = Stopwatch.StartNew();
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        if (data is not BucketsQueryResultData buckets) throw new Exception("The query did not return the ids of a collection of nodes. ");
        var ids = buckets.Ids;
        var guids = new byte[ids.Length * 16];
        for (var i = 0; i < ids.Length; i++) {
            if (s.Datastore.TryGetGuid(ids[i], out var guid, adminContext)) guid.TryWriteBytes(guids.AsSpan(i * 16, 16));
        }
        sw.Stop();
        return new {
            Count = ids.Length,
            Total = buckets.TotalCount,
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Query = queryString,
            IntIds = intBytes(ids),
            Guids = guids,
        };
    }

    /// <summary>
    /// The INTERNAL ids of every node a query matches, without handing them to the browser.
    ///
    /// This is what "the whole result" means on the server: a selection of a million nodes is a QUERY
    /// in the browser, and is resolved here at the moment something is done with it. The ids stay as
    /// the query gave them - the int the store addresses a node by - because everything written here
    /// takes those: turning a million of them into guids for the sake of the call signature is a
    /// million lookups and thirty megabytes for nothing.
    /// </summary>
    async Task<int[]> idsOf(SearchPayload p) => (await idsOf(p, maxSelectAll)).Ids;

    /// <summary>
    /// The same, bounded: the first `take` of them, and beside it how many the search found
    /// altogether - which is how a reader of part of a selection can say what part it read.
    /// </summary>
    async Task<(int[] Ids, int Total)> idsOf(SearchPayload p, int take, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        take = take > 0 ? Math.Min(take, maxSelectAll) : maxSelectAll;
        var search = p with { Page = 0, PageSize = take, Facets = false };
        var queryString = queryFor(s, dm, search, typeId, 0, take) + ".Buckets()";
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        if (data is not BucketsQueryResultData buckets) throw new Exception("The query did not return the ids of a collection of nodes. ");
        return (buckets.Ids, buckets.TotalCount);
    }

    /// <summary>
    /// How many nodes the combined form's survey reads before it stops and says how far it got.
    ///
    /// The form shows what a selection holds in COMMON: a property every node agrees on is shown as
    /// that value, and one they disagree on is shown blank and marked as differing. Agreement is a
    /// claim about the WHOLE selection made from however much of it was actually looked at, so this
    /// looks at as much of it as it can - node after node until every property has been caught
    /// disagreeing, at which point there is nothing left to learn and it stops early, or until this
    /// many have been read. Past that the page says what it read, because a value that held for a
    /// hundred thousand nodes still says nothing certain about two million.
    ///
    /// It is a hundred thousand rather than everything because this is a read per node: a scan of
    /// two million takes minutes, and the answer it would give is the same one in all but the rarest
    /// case. Nothing about it is a bound on the SELECTION - a selection is any size at all, and what
    /// is written from the form is written to every node in it.
    /// </summary>
    const int maxCommonRead = 100_000;

    /// <summary>
    /// What a selection of nodes holds in common, for the form that edits them together.
    ///
    /// Answers, per property of the first node read: whether the nodes disagree about it, whether it
    /// is missing from one of their types altogether, and a handful of the distinct values found -
    /// in the shape the form's own fields take, so the page formats them with the same code it
    /// formats everything else with. What does NOT come back is the nodes: the browser reads a few
    /// hundred of them to build the form (see query.nodes), and a hundred thousand node forms is six
    /// hundred megabytes of json for a question that fits in a line per property.
    ///
    /// The scan drops a property the moment it is caught disagreeing - there is nothing further to
    /// learn about it - and stops altogether once every property has been dropped, which on a real
    /// selection of anything but near-identical nodes happens within a handful of reads. What it
    /// costs in the bad case is one node read each, and for a relation property still agreeing, one
    /// relation lookup each.
    /// </summary>
    async Task<object> common(CommonPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var take = p.Take > 0 ? Math.Min(p.Take, maxCommonRead) : maxCommonRead;
        var sw = Stopwatch.StartNew();
        int[] ints;
        int total;
        if (p.Search != null) {
            (ints, total) = await idsOf(p.Search with { StoreId = p.StoreId }, take, cancel);
        } else if (p.IntIds != null && p.IntIds.Length > 0) {
            var all = intIdsOf(p.IntIds);
            total = all.Length;
            ints = all.Length > take ? all[..take] : all;
        } else {
            var guids = p.Ids ?? [];
            total = guids.Length;
            ints = [];
        }
        // by guid only when a node was handed over from another page, which is one node at a time
        var byGuid = ints.Length == 0 ? (p.Ids ?? []).Take(take).ToArray() : [];

        var found = new List<Agreement>();
        var open = new List<Agreement>(); // the ones still agreeing: the only ones worth another read
        var read = 0;
        foreach (var n in nodesOf(s, ints, byGuid)) {
            if (!dm.NodeTypes.TryGetValue(n.NodeType, out var type)) continue;
            read++;
            if (read == 1) {
                // the first node decides what is asked about at all, as it does in the form itself
                foreach (var property in type.AllProperties.Values.Where(x => !x.Internal && surveyed(x))) {
                    var a = new Agreement(property) { Key = commonKey(s, n, property) };
                    var value = shortValue(s, dm, type, n, property);
                    if (value != null) a.Values.Add(value);
                    found.Add(a);
                    open.Add(a);
                }
                continue;
            }
            for (var k = open.Count - 1; k >= 0; k--) {
                var a = open[k];
                if (!type.AllProperties.ContainsKey(a.Property.Id)) {
                    // not on every selected node: the form does not show it, so there is no
                    // agreement to work out either
                    a.Missing = true;
                    open.RemoveAt(k);
                    continue;
                }
                if (commonKey(s, n, a.Property) == a.Key) continue;
                a.Mixed = true;
                var value = shortValue(s, dm, type, n, a.Property);
                if (value != null) a.Values.Add(value);
                open.RemoveAt(k);
            }
            if (open.Count == 0) break; // every property has been caught differing: nothing left to learn
        }
        sw.Stop();
        return new {
            Read = read,
            Total = total,
            Settled = open.Count == 0, // it stopped because it knew, not because it ran out of room
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Properties = found.Select(a => new { Id = a.Property.Id, a.Mixed, a.Missing, Values = a.Values.ToArray() }).ToArray(),
        };
    }

    /// <summary>What one property of a selection has turned out to be, as the survey reads through it.</summary>
    sealed class Agreement(PropertyModel property) {
        public PropertyModel Property { get; } = property;
        /// <summary>the first node's value, as the text the others are held against</summary>
        public string Key { get; init; } = string.Empty;
        public bool Mixed { get; set; }
        public bool Missing { get; set; }
        /// <summary>the distinct values seen, which is the first one and the one that differed from it</summary>
        public List<object> Values { get; } = [];
    }

    /// <summary>The nodes of a survey, by whichever id shape it was given; one that is gone is left out.</summary>
    static IEnumerable<INodeDataExternal> nodesOf(NodeStore s, int[] ints, Guid[] guids) {
        foreach (var id in ints) if (s.Datastore.TryGet(id, out var n, adminContext)) yield return n;
        foreach (var id in guids) if (s.Datastore.TryGet(id, out var n, adminContext)) yield return n;
    }

    /// <summary>
    /// Whether a property is one the survey has anything to say about. A stored vector and a byte
    /// array are not: the form shows them as a size and never compares them, so asking whether two
    /// nodes agree about one would be a question the page cannot act on - and one that would keep
    /// the scan reading to the bound every time, since the answer is always yes.
    /// </summary>
    static bool surveyed(PropertyModel property) => property is not FloatArrayPropertyModel and not ByteArrayPropertyModel;

    /// <summary>
    /// A node's value for one property as text to compare by: equal text is the same value. It is
    /// not the value the form shows - see shortValue for that - just something cheap that two nodes
    /// can be held against each other with, which is why a relation is its related ids in order and
    /// a file is the id of the file rather than anything about it.
    /// </summary>
    static string commonKey(NodeStore s, INodeDataExternal n, PropertyModel property) {
        if (property is RelationPropertyModel) return string.Join(",", related(s, property.Id, n.Id).Select(r => r.Id));
        n.TryGetValue(property.Id, out var value);
        return value switch {
            null => string.Empty,
            string text => text,
            Guid[] guids => string.Join(",", guids),
            int[] ints => string.Join(",", ints),
            string[] strings => string.Join("\u0001", strings),
            IInnerNodeDataMap map => string.Join(",", map.Select(inner => inner.Id)),
            FileValue file => file.IsEmpty ? string.Empty : file.FileId.ToString(),
            PasswordValue password => passwordKey(password),
            DateTime time => time.Ticks.ToString(CultureInfo.InvariantCulture),
            DateTimeOffset offset => offset.UtcTicks.ToString(CultureInfo.InvariantCulture) + "|" + offset.Offset.Ticks,
            GeoCoordinate geo => geo.IsEmpty ? string.Empty : geo.Latitude.ToString(CultureInfo.InvariantCulture) + "," + geo.Longitude.ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    /// <summary>
    /// The value the FORM would show for this property of this node, for the short scalar kinds the
    /// page lists the differing values of - and null for everything else, which it does not. It is
    /// taken from the property view itself rather than written out again here, so that a date, a
    /// long past 2^53 and an enum's number arrive in exactly the shape the page already knows how to
    /// read; building one view is a handful of allocations and happens twice per property at most.
    /// </summary>
    static object? shortValue(NodeStore s, Datamodel dm, NodeTypeModel type, INodeDataExternal n, PropertyModel property) {
        var shown = property is StringPropertyModel { StringType: StringValueType.AnyString or StringValueType.SingleLineText or StringValueType.MultiLineText }
            or IntegerPropertyModel or LongPropertyModel
            or DecimalPropertyModel or DoublePropertyModel or BooleanPropertyModel or GuidPropertyModel
            or DateTimePropertyModel or DateTimeOffsetPropertyModel or TimeSpanPropertyModel;
        if (!shown) return null;
        return propertyView(s, dm, type, n, property).Value;
    }

    /// <summary>
    /// The same write as query.saveMany, to every node a query matches rather than to a list of ids.
    ///
    /// A property is written to the whole set in ONE action (see Transaction.UpdateIfDifferentProperty
    /// for a set of ids), so a field written across two million nodes is a transaction of one action
    /// rather than two million, and no node is read to get there. Relations are the exception: what
    /// is written there is the DIFFERENCE from what each node already has, so they are done one node
    /// at a time and are refused on a selection too large to do that for.
    /// </summary>
    async Task<object> saveAll(SaveAllPayload p) {
        if (p.Search == null) throw new Exception("No query to save to. ");
        var ids = await idsOf(p.Search with { StoreId = p.StoreId });
        return await saveByIds(p.StoreId, ids, p.Values, p.Relations);
    }

    /// <summary>The write itself, to a set of nodes held by internal id (see saveAll for what it costs).</summary>
    async Task<object> saveByIds(Guid storeId, int[] ids, Dictionary<string, JsonElement>? values, Dictionary<string, Guid[]>? relations) {
        var s = store(storeId);
        var dm = s.Datastore.Datamodel;
        if (ids.Length == 0) return new { Changed = 0 };
        var transaction = s.CreateTransaction();
        var changed = 0;
        foreach (var pair in values ?? []) {
            var property = writableProperty(dm, pair.Key);
            if (property is RelationPropertyModel) throw new Exception("Relations are saved through \"relations\", not \"values\". ");
            if (pair.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) transaction.ResetProperty(ids, property.Id);
            else transaction.UpdateIfDifferentProperty(ids, property.Id, parse(property, pair.Value));
            changed += ids.Length;
        }
        if ((relations?.Count ?? 0) > 0) {
            if (ids.Length > maxRelationsPerSave)
                throw new Exception("A relation is written as the difference from what each node already has, which has to be worked out one node at a time. That is more than "
                    + maxRelationsPerSave + " nodes; narrow the selection, or change the other fields on their own. ");
            foreach (var id in ids) {
                var guid = s.Datastore.GetGuid(id);
                foreach (var pair in relations!) {
                    var property = writableProperty(dm, pair.Key);
                    if (property is not RelationPropertyModel) throw new Exception("Property " + property.CodeName + " is not a relation. ");
                    changed += relate(s, transaction, guid, property.Id, pair.Value ?? []);
                }
            }
        }
        if (changed == 0) return new { Changed = 0 };
        await transaction.ExecuteAsync();
        return new { Changed = changed };
    }

    /// <summary>And the same delete, to every node a query matches - by internal id, as the query gave them.</summary>
    async Task<object> deleteAll(SearchPayload p) {
        var s = store(p.StoreId);
        var ids = await idsOf(p);
        if (ids.Length == 0) return new { Deleted = 0 };
        var transaction = s.CreateTransaction();
        transaction.Delete(ids);
        await transaction.ExecuteAsync();
        return new { Deleted = ids.Length };
    }

    /// <summary>
    /// A property by id, checked against the data model rather than against one node's type: a write
    /// to a whole query has no single type to look it up on, and the store refuses a property a node
    /// does not have when the action runs, which is the same answer one step later.
    /// </summary>
    static PropertyModel writableProperty(Datamodel dm, string key) {
        if (!Guid.TryParse(key, out var propertyId)) throw new Exception("Not a property id: " + key + ". ");
        if (!dm.Properties.TryGetValue(propertyId, out var property)) throw new Exception("There is no property with id " + key + " in the data model. ");
        if (property.Internal) throw new Exception("Property " + property.CodeName + " is maintained by the database. ");
        return property;
    }

    // ---- the map view: the result set as points on the world ----

    // How many points one map may hold. A point is twelve bytes on the wire - an id and a position -
    // and every one of them is placed again on every pan of the map, so a million is about where a
    // map stops telling anyone anything and becomes a fog; a larger result maps its first million
    // and says so.
    const int maxMapPoints = 1_000_000;
    // A coordinate travels as two int32 at ten million to the degree. That is the grid the store
    // snaps them to anyway (about a centimetre), so nothing is lost, and it is half of what a pair
    // of doubles would cost - which at a million points is eight megabytes of the answer.
    const double mapCoordinateScale = 1e7;

    /// <summary>
    /// The result of the page's search as points on the world: the id and the position of every node
    /// in it that has one, and - for the property the points are coloured by - one group per value
    /// with the group each point falls in, exactly as the visual pivot colours its cards.
    ///
    /// The positions come from the geo index rather than from the nodes (ICoordinateSource), so a
    /// map of a million points reads no nodes at all. A node whose position is empty is not on the
    /// map and is not counted as one: what comes back says how many were found, how many of those
    /// were looked at, and how many of THOSE had somewhere to be.
    /// </summary>
    async Task<object> map(MapPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        if (!dm.Properties.TryGetValue(p.PropertyId, out var geoProperty) || geoProperty.PropertyType != PropertyType.GeoCoordinate)
            throw new Exception("A map needs a property holding a position (GeoCoordinate) to place the nodes by. ");
        var wanted = Math.Clamp(p.MaxPoints <= 0 ? maxMapPoints : p.MaxPoints, 1, maxMapPoints);
        // the same search as the list, as one page as large as the map may be, with the positions and
        // the grouping as clauses of the query: a facet selection contributes its filter only, no
        // bucket of it is counted
        var search = new SearchPayload(p.StoreId, p.TypeId, p.Text, p.SemanticRatio, p.MinimumSimilarity, p.Selections, null, 0, wanted, Facets: false,
            Match: p.Match, AnyWord: p.AnyWord);
        var queryString = queryFor(s, dm, search, typeId, 0, wanted) + ".Coordinates(" + propertyRef(geoProperty) + ")" + bucketClauses(dm, p.Properties);

        var sw = Stopwatch.StartNew();
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        if (data is not CoordinatesQueryResultData located) throw new Exception("The query did not return the positions of a collection of nodes. ");
        var ids = located.Ids;
        var position = positionsOf(ids);
        var coordinates = new byte[ids.Length * 8];
        for (var i = 0; i < ids.Length; i++) {
            var c = located.Coordinates[i];
            BinaryPrimitives.WriteInt32LittleEndian(coordinates.AsSpan(i * 8, 4), (int)Math.Round(c.Latitude * mapCoordinateScale));
            BinaryPrimitives.WriteInt32LittleEndian(coordinates.AsSpan(i * 8 + 4, 4), (int)Math.Round(c.Longitude * mapCoordinateScale));
        }
        var properties = groupsView(dm, located.Properties, ids.Length, position);
        sw.Stop();
        var idBytes = intBytes(ids);
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            PropertyName = geoProperty.CodeName,
            Total = located.TotalCount, // how many the search found
            Read = located.Read,        // how many of them this map looked at (the cap)
            Count = ids.Length,         // and how many of those had a position
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Query = queryString,
            Ids = idBytes,
            Coordinates = coordinates,
            Properties = properties,
        };
    }

    // ---- the word cloud: what the result set is written about ----

    // A cloud is a picture of a vocabulary, and a vocabulary with two thousand words in it is not a
    // picture of anything - the smallest would be unreadable long before then.
    const int maxCloudWords = 500;
    const int defaultCloudWords = 150;
    // A runaway guard rather than a latency target. Counting reads every term of the index, so the
    // cost follows the index and not the result set; without a bound, one click on a large database
    // would hold a read for as long as it took to walk all of it. A count that hits this says so and
    // the page shows it as partial.
    const long maxCloudPostings = 25_000_000;

    /// <summary>
    /// Which words the result set holds, and how often, read out of the word index of one of its
    /// string properties (<see cref="IWordSource"/>). Not a page of anything: the count is over the
    /// whole result, however large it is, because no node is read to produce it - the query below is
    /// built without paging for that reason, exactly as the pivot is.
    ///
    /// Only some text indexes can do this (the memory and native ones can, an engine of one's own
    /// may not), so the page asks pivotModel which properties can before offering the view at all. The
    /// check is repeated here because a payload can name any property.
    /// </summary>
    async Task<object> cloud(CloudPayload p, CancellationToken cancel = default) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        var typeId = queriedType(dm, p.TypeId);
        var nodeType = dm.NodeTypes[typeId];
        if (!dm.Properties.TryGetValue(p.PropertyId, out var property) || property is not StringPropertyModel { IndexedByWords: true })
            throw new Exception("A word cloud needs a text property indexed by words to read the words from. ");
        if (!s.Datastore.CanCountWords(p.PropertyId, adminContext))
            throw new Exception("The words of \"" + property.CodeName + "\" cannot be counted: the text index holding them cannot list the words it holds. Only the memory and the native text index can. ");

        var q = s.QueryType(typeId, adminContext);
        if (!string.IsNullOrWhiteSpace(p.Text)) q = q.WhereSearch(applyMatch(p.Text, p.Match), p.SemanticRatio, (float?)p.MinimumSimilarity, p.AnyWord);
        var selections = (p.Selections ?? []).Where(sel => dm.Properties.ContainsKey(sel.PropertyId) && sel.Values?.Length > 0).ToArray();
        string queryString;
        if (selections.Length == 0) {
            queryString = q.ToString()!;
        } else { // the selection is the filter; its buckets are neither asked for nor counted
            var fq = q.Facets();
            foreach (var selection in selections) {
                foreach (var value in selection.Values!) {
                    if (value.Value == null) fq = fq.SetFacetMissingValue(selection.PropertyId);
                    else if (value.Value2 == null) fq = fq.SetFacetValue(selection.PropertyId, value.Value);
                    else fq = fq.SetFacetRangeValue(selection.PropertyId, value.Value, value.Value2);
                }
            }
            queryString = fq.ToString()!;
        }

        // the count as a clause of the query, answered inside the store's read lock: how many words,
        // the floor under a word's count and its length, and the runaway guard. The ignore list is
        // lowercased because that is how the index holds its words, and it is compared against those
        // rather than against what was typed.
        var maxWords = Math.Clamp(p.MaxWords <= 0 ? defaultCloudWords : p.MaxWords, 1, maxCloudWords);
        var ignore = (p.Ignore ?? []).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim().ToLowerInvariant()).Distinct().ToArray();
        queryString += ".Words(" + propertyRef(property) + ", " + maxWords.ToString(CultureInfo.InvariantCulture)
            + ", " + Math.Max(1, p.MinDocuments).ToString(CultureInfo.InvariantCulture)
            + ", " + Math.Max(0, p.MinWordLength).ToString(CultureInfo.InvariantCulture)
            + ", " + maxCloudPostings.ToString(CultureInfo.InvariantCulture) + ")";
        if (ignore.Length > 0) queryString += ".IgnoreWords(" + string.Join(", ", ignore.Select(w => w.ToStringLiteral())) + ")";
        if (p.ExcludeNumbers) queryString += ".ExcludeNumbers()";

        var sw = Stopwatch.StartNew();
        var data = await s.Datastore.QueryAsync(queryString, [], readContext(cancel));
        if (data is not WordsQueryResultData words) throw new Exception("The query did not return the words of a collection of nodes. ");
        var counted = words.Words;
        sw.Stop();
        return new {
            TypeId = typeId,
            TypeName = nodeType.CodeName,
            PropertyName = property.CodeName,
            Total = words.TotalCount, // how many nodes the words were counted over
            DurationMs = sw.Elapsed.TotalMilliseconds,
            Query = queryString,
            // how many distinct words the result holds in all, against the few the cloud can draw
            counted.DistinctWords,
            // what an inverse document frequency needs, so the page can weigh a word by how much it
            // belongs to this result rather than by how common it is everywhere
            counted.IndexDocuments,
            counted.PostingsEvaluated,
            counted.Truncated,
            Words = counted.Words.Select(w => (object)new {
                w.Word,
                w.Documents,
                w.Occurrences,
                w.DocumentsInIndex,
            }).ToArray(),
        };
    }

    // ---- what a card shows when it is large enough to be read ----

    /// <summary>
    /// The name and the picture of the given cards, asked for by the browser for the cards on its
    /// screen once they are wide enough to carry them. The picture is the first file property of the
    /// node, in the model's order, that holds an image the store can convert; a node without one gets
    /// null and the browser draws a placeholder. The version is the file's hash, so the browser can
    /// keep a picture for as long as the file stays the same and no longer.
    /// </summary>
    object cards(CardsPayload p) => CardsOf(store(p.StoreId), p.Ids, adminContext, null);

    /// <summary>
    /// What a reader outside the admin UI may see of a card: whether a node is one at all, which file property its
    /// picture may come from, and what it is called. The admin UI reads with none of these (null): every node, every
    /// picture, and the name the query section gives a node.
    /// </summary>
    internal sealed record CardRules(Func<INodeData, bool> Visible, Func<INodeData, Guid, bool> Picture, Func<Datamodel, INodeData, string> Name);

    /// <summary>The names and pictures of a set of cards (see <see cref="cards"/>), read in the given context under the given rules.</summary>
    internal static object CardsOf(NodeStore s, int[]? ids, QueryContext? ctx, CardRules? rules) {
        var dm = s.Datastore.Datamodel;
        var probe = cardAdjustment(cardImageLevels[0]); // what the picture would be converted with, to ask whether it can be
        var result = new List<object>();
        foreach (var id in (ids ?? []).Distinct().Take(maxCardsPerLookup)) {
            if (!s.Datastore.TryGet(id, out var n, ctx)) continue; // a card of a node that is gone: the browser keeps it blank
            if (rules != null && !rules.Visible(n)) continue;
            Guid? image = null;
            string? version = null;
            var width = 0; // the original's size, 0 until the store has read the file's metadata
            var height = 0;
            if (dm.NodeTypes.TryGetValue(n.NodeType, out var type)) {
                foreach (var property in type.AllProperties.Values) {
                    if (property is not FilePropertyModel || property.Internal) continue;
                    if (rules != null && !rules.Picture(n, property.Id)) continue;
                    if (!n.TryGetValue(property.Id, out var value) || value is not FileValue file || file.IsEmpty) continue;
                    if (file.FileType != FileType.Image) continue;
                    var path = new PropertyPath(id, property.Id);
                    if (!s.Datastore.CanConvert(path, probe, ctx)) continue; // a vector image, or a format no converter reads
                    image = property.Id;
                    version = file.Hash.Length > 8 ? file.Hash[..8] : file.Hash;
                    width = file.Width;
                    height = file.Height;
                    break;
                }
            }
            result.Add(new { Id = id, Name = rules != null ? rules.Name(dm, n) : nameTextOf(dm, n), Image = image, Version = version, Width = width, Height = height });
        }
        return new { Cards = result };
    }

    /// <summary>
    /// The picture of a card at one of the widths in <see cref="cardImageLevels"/>: the image cropped
    /// to fill the card's picture area, converted by the store like any other adjusted file, so it
    /// lands in the store's conversion cache and is the same bytes a public url of it would serve.
    /// Square, because the picture fills the whole of the card it is drawn on (imageShare in
    /// cardField.ts, which this must agree with).
    /// </summary>
    internal static FileAdjustmentImage cardAdjustment(int level) {
        var adj = new FileAdjustmentImage {
            Width = level,
            Height = level,
            CropMode = ImageCropMode.Fill,
            Quality = level <= 256 ? 72 : 80, // a small picture is seen small; the larger ones are what is looked at
        };
        adj.BasicSanitization();
        return adj;
    }

    /// <summary>
    /// The adjustment that cuts a tile out of a card's picture: the part from (X, Y) spanning Size
    /// of the picture's width and height - fractions of the picture, which is the square middle of
    /// the original that the whole-picture levels show - made Width pixels wide. The adjustment names
    /// the rectangle of the original, so it is one resample however deep the zoom, and the region
    /// handed back to the browser is exactly what was cut.
    /// </summary>
    internal static FileAdjustmentImage tileAdjustment(int w, int h, CardTilePayload tile, out float[] region) {
        var tw = cardTileWidths.Contains(tile.Width) ? tile.Width : cardTileWidths[1];
        var size = Math.Clamp(tile.Size, 1.0 / 4096, 0.5); // a tile is at most half the picture: the whole of it is a level
        var x0 = Math.Clamp(tile.X, 0, 1 - size);
        var y0 = Math.Clamp(tile.Y, 0, 1 - size);
        double pw = Math.Min(w, h); // the picture, in original pixels: the square middle of it
        double ph = pw;
        double px0 = (w - pw) / 2, py0 = (h - ph) / 2;
        // square to the pixel, so the Fill resize scales the rectangle without cropping any of it
        var sw = Math.Clamp((int)Math.Round(size * pw) / 4 * 4, 4, (int)pw / 4 * 4);
        var sh = sw;
        var sx = Math.Clamp((int)Math.Round(px0 + x0 * pw), 0, w - sw);
        var sy = Math.Clamp((int)Math.Round(py0 + y0 * ph), 0, h - sh);
        var adj = new FileAdjustmentImage {
            Width = tw,
            Height = tw,
            CropMode = ImageCropMode.Fill,
            Quality = 80,
            SourceX = sx,
            SourceY = sy,
            SourceWidth = sw,
            SourceHeight = sh,
        };
        adj.BasicSanitization();
        region = [(float)((sx - px0) / pw), (float)((sy - py0) / ph), (float)((sx + sw - px0) / pw), (float)((sy + sh - py0) / ph)];
        return adj;
    }

    /// <summary>
    /// The pictures of a batch of cards, as one response: a stream of records, each an int32 node
    /// id, a status byte (0 ready, 1 still converting, 2 no picture, 3 no tile), a flags byte (bit 0:
    /// a region follows), an int32 length, then - for a tile - the region it shows as four floats
    /// (x0, y0, x1, y1 in picture fractions), then that many bytes of image. A plain item is the
    /// whole picture at the batch's level; an item with a Tile is a part of it (see
    /// <see cref="tileAdjustment"/>). The records are written in the order the pictures come ready,
    /// each flushed as it is, so the first pictures reach the browser while the rest are still being
    /// made. One request for a batch rather than one per picture, because a browser on plain http
    /// gives a host six connections, and a screen of cards is hundreds of pictures.
    /// </summary>
    internal Task WriteCardImages(HttpContext http, CardImagesPayload p) => WriteCardImagesOf(http, store(p.StoreId), p.Level, p.Items, adminContext, null, tiles: true);

    /// <summary>
    /// The pictures of a batch of cards (see <see cref="WriteCardImages"/>), read in the given context. Under rules, a
    /// node that is not a card, or a property its picture may not come from, answers "no picture" without anything
    /// being read or converted; without tiles, a tile is answered "no tile" the same way.
    /// </summary>
    internal static async Task WriteCardImagesOf(HttpContext http, NodeStore s, int requestedLevel, CardImageItem[]? requested, QueryContext? ctx, CardRules? rules, bool tiles) {
        var level = cardImageLevels.Contains(requestedLevel) ? requestedLevel : cardImageLevels[2];
        var items = (requested ?? []).Take(maxCardImagesPerBatch).ToArray();
        var levelAdj = cardAdjustment(level);
        http.Response.ContentType = "application/octet-stream";
        http.Response.Headers.CacheControl = "no-store";
        var body = http.Response.Body;
        var gate = new SemaphoreSlim(1, 1); // one record at a time on the wire; the conversions run beside each other
        // a tile conversion holds the whole source in memory, so fewer of those run at once
        var lanes = items.Any(i => i.Tile != null) ? Math.Clamp(Environment.ProcessorCount / 4, 1, 4) : Math.Clamp(Environment.ProcessorCount, 4, 16);
        var options = new ParallelOptions { MaxDegreeOfParallelism = lanes, CancellationToken = http.RequestAborted };
        await Parallel.ForEachAsync(items, options, async (item, ct) => {
            byte status;
            byte[] bytes = [];
            float[]? region = null;
            try {
                if (item.Tile != null && !tiles) throw new TileUnavailable();
                if (rules != null && (!s.Datastore.TryGet(item.Id, out var n, ctx) || !rules.Visible(n) || !rules.Picture(n, item.P))) throw new PictureUnavailable();
                var path = new PropertyPath(item.Id, item.P);
                var adj = levelAdj;
                if (item.Tile != null) {
                    // a tile needs the original's size, which the store reads from the file after
                    // the upload; until it has, the card keeps its whole picture
                    if (!s.Datastore.TryGetValue<FileValue>(path, out var file, ctx) || file.IsEmpty || file.Width <= 0 || file.Height <= 0) throw new TileUnavailable();
                    adj = tileAdjustment(file.Width, file.Height, item.Tile, out region);
                }
                var state = await s.Datastore.GetFileStreamAndState(path, adj, cardImageWaitMs, ctx, firstInQueue: true);
                if (state.IsReady) {
                    using var stream = state.Stream;
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, ct);
                    bytes = buffer.ToArray();
                    status = 0;
                } else {
                    state.Stream.Dispose(); // the engine's status picture, which is not for a card
                    // still on its way, or given up on: the browser asks again for the first and not the second
                    var failed = s.Datastore.TryGetConversionInfo(path, adj, false, out var progress, ctx) && progress.Status == FileConversionStatus.Error;
                    status = failed ? (item.Tile != null ? (byte)3 : (byte)2) : (byte)1;
                }
            } catch (OperationCanceledException) {
                throw;
            } catch (TileUnavailable) {
                status = 3;
            } catch (PictureUnavailable) {
                status = 2;
            } catch (Exception) {
                status = item.Tile != null ? (byte)3 : (byte)2; // the file is gone, or the property no longer holds one
            }
            if (status != 0) region = null;
            var header = new byte[10 + (region != null ? 16 : 0)];
            BinaryPrimitives.WriteInt32LittleEndian(header, item.Id);
            header[4] = status;
            header[5] = region != null ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), bytes.Length);
            if (region != null) for (var i = 0; i < 4; i++) BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(10 + i * 4), region[i]);
            await gate.WaitAsync(ct);
            try {
                await body.WriteAsync(header, ct);
                if (bytes.Length > 0) await body.WriteAsync(bytes, ct);
                await body.FlushAsync(ct);
            } finally {
                gate.Release();
            }
        });
    }
    sealed class TileUnavailable : Exception { }
    sealed class PictureUnavailable : Exception { }

    sealed record StorePayload(Guid StoreId);
    sealed record NodePayload(Guid StoreId, Guid Id, Guid? RevisionId = null);
    /// <summary>
    /// A set of nodes, by guid or - for a selection made in one of the pictures, which knows nodes by
    /// the id the store addresses them with - as int32 little-endian bytes. Whichever is given.
    /// </summary>
    sealed record NodesPayload(Guid StoreId, Guid[]? Ids, byte[]? IntIds = null);
    internal sealed record PivotModelPayload(Guid StoreId, Guid? TypeId, string? PropertyScope = null);
    internal sealed record CloudPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity, FacetSelection[]? Selections,
        Guid PropertyId, int MaxWords, int MinDocuments, int MinWordLength, string[]? Ignore, bool ExcludeNumbers,
        string? Match = null, bool AnyWord = false);
    /// <summary>Mode: auto | values | ranges, or a calendar interval (year, quarter, month, week, day, hour) on a date property.</summary>
    internal sealed record PivotLevelPayload(Guid PropertyId, string? Mode);
    internal sealed record PivotMeasurePayload(string Function, Guid? PropertyId);
    internal sealed record PivotAxisOptionsPayload(int MaxGroups = 0, string? SortByMeasure = null, bool Descending = true, bool OtherGroup = false, bool IncludeMissing = false);
    internal sealed record PivotPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity, FacetSelection[]? Selections,
        PivotLevelPayload[]? Rows, PivotLevelPayload[]? Columns, PivotMeasurePayload[]? Measures,
        PivotAxisOptionsPayload? RowOptions, PivotAxisOptionsPayload? ColumnOptions, bool SubTotals = false, int MaxCells = 0, int RowPage = 0, int RowPageSize = 0,
        string? Match = null, bool AnyWord = false);
    internal sealed record GroupByPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity, FacetSelection[]? Selections,
        PivotLevelPayload[]? Keys, PivotMeasurePayload[]? Measures, bool IncludeMissing = true, string? SortBy = null, bool Descending = true, int Page = 0, int PageSize = 200,
        string? Match = null, bool AnyWord = false);
    /// <summary>A property the visual pivot groups by; Mode: auto | values | ranges, or a calendar interval on a date property.</summary>
    internal sealed record VisualLevelPayload(Guid PropertyId, string? Mode);
    internal sealed record VisualPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity, FacetSelection[]? Selections,
        VisualLevelPayload[]? Properties, int MaxCards = 0, Guid? SortBy = null, bool SortDescending = false,
        string? Match = null, bool AnyWord = false);
    /// <summary>PropertyId is the position the points are placed by; Properties are grouped for their colours, as the visual pivot's are.</summary>
    internal sealed record MapPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity, FacetSelection[]? Selections,
        Guid PropertyId, VisualLevelPayload[]? Properties, int MaxPoints = 0,
        string? Match = null, bool AnyWord = false);
    sealed record NodeIntPayload(Guid StoreId, int Id);
    /// <summary>The nodes to find the guids of (see nodeGuids), as int32 little-endian bytes.</summary>
    sealed record NodeIntsPayload(Guid StoreId, byte[]? Ids);
    /// <summary>The cards to name and find the picture of, by their int ids.</summary>
    sealed record CardsPayload(Guid StoreId, int[]? Ids);
    /// <summary>One card's picture to make: the node's int id and the file property it is in; with a Tile, a part of the picture instead of the whole.</summary>
    internal sealed record CardImageItem(int Id, Guid P, CardTilePayload? Tile = null);
    /// <summary>A part of a card's picture: from (X, Y), Size of the picture's width and height, all as fractions of it; made Width pixels wide (one of cardTileWidths).</summary>
    internal sealed record CardTilePayload(double X, double Y, double Size, int Width);
    /// <summary>A batch of card pictures at one width (Level, one of cardImageLevels).</summary>
    internal sealed record CardImagesPayload(Guid StoreId, int Level, CardImageItem[]? Items);
    internal sealed record FacetSelectionValue(string? Value, string? Value2);
    internal sealed record FacetSelection(Guid PropertyId, FacetSelectionValue[]? Values);
    internal sealed record SearchPayload(Guid StoreId, Guid? TypeId, string? Text, double? SemanticRatio, double? MinimumSimilarity,
        FacetSelection[]? Selections, Guid[]? Expanded, int Page = 0, int PageSize = 25, bool Table = false, bool Facets = true,
        string? SortBy = null, bool SortDescending = false, string[]? Columns = null, bool Edit = false,
        // the csv export only: how many rows the file is to hold, 0 for as many as there are. Where they
        // start is Page, as it is for the search: exporting the page on screen is the same numbers again.
        int CsvRows = 0,
        // A view that draws the result rather than lists it - the pivot, the groups, the visual
        // pivot, the map, the word cloud - asks with this set: it needs the total and the facets and
        // not one node's values. False is the list, which is what an older page asking without the
        // field means too.
        bool Summary = false,
        // How the words of Text are matched (see applyMatch): wildcard - the default and what an
        // older page asking without the field means - fuzzy, or exact. AnyWord true finds the nodes
        // holding ANY of the words rather than all of them (the engine's orSearch).
        string? Match = null, bool AnyWord = false,
        // "type": the selected type's own properties; anything else: its subtypes' too
        string? PropertyScope = null);
    internal sealed record ColumnsPayload(Guid StoreId, Guid? TypeId);
    sealed record SavePayload(Guid StoreId, Guid Id, Dictionary<string, JsonElement>? Values, Dictionary<string, Guid[]>? Relations, Guid? RevisionId = null);
    sealed record SaveManyPayload(Guid StoreId, Guid[]? Ids, Dictionary<string, JsonElement>? Values, Dictionary<string, Guid[]>? Relations, byte[]? IntIds = null);
    /// <summary>
    /// The nodes to work out what is held in common by (see common): a list of ids in either shape,
    /// or the SEARCH behind a selection of a whole result, which is resolved here rather than sent.
    /// Take bounds how many are read; 0 is as many as maxCommonRead allows.
    /// </summary>
    sealed record CommonPayload(Guid StoreId, Guid[]? Ids, byte[]? IntIds, SearchPayload? Search, int Take = 0);
    /// <summary>A write to every node a query matches (see saveAll): the search, and the same values and relations a save of a list takes.</summary>
    sealed record SaveAllPayload(Guid StoreId, SearchPayload? Search, Dictionary<string, JsonElement>? Values, Dictionary<string, Guid[]>? Relations);
    sealed record CreatePayload(Guid StoreId, Guid TypeId);
    sealed record InnerNodePayload(Guid? Id, Guid TypeId, Dictionary<string, JsonElement>? Values);
    sealed record SaveEmbeddedPayload(Guid StoreId, Guid Id, Guid PropertyId, InnerNodePayload[]? Nodes, Guid? RevisionId = null);
    sealed record SaveMetaPayload(Guid StoreId, Guid Id, Dictionary<string, JsonElement>? Values, Guid? RevisionId = null);
    sealed record VersionsPayload(Guid StoreId, Guid Id, int MaxCount = 50, Guid? RevisionId = null);
    sealed record LookupPayload(Guid StoreId, Guid[]? TypeIds, string? Text, int Take = 20);
    sealed record FileTargetPayload(Guid StoreId, Guid PropertyId);
    /// <summary>UploadId names the staged temp file; Size is what the client believes it sent.</summary>
    sealed record FileCommitPayload(Guid StoreId, Guid Id, Guid PropertyId, Guid UploadId, string? FileName, long Size, Guid? RevisionId = null);
    sealed record FileClearPayload(Guid StoreId, Guid Id, Guid PropertyId, Guid? RevisionId = null);
    /// <summary>
    /// Timestamp names the version in the log; MaxCount is how far the form has walked the chain.
    /// The timestamp travels as TEXT: it is UTC ticks, far past what a javascript number holds
    /// exactly, and the history sends it as text for the same reason.
    /// </summary>
    sealed record RestoreVersionPayload(Guid StoreId, Guid Id, string? Timestamp, int MaxCount = 50, Guid? RevisionId = null);
}
