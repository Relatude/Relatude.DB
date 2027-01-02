# Pitfalls, gotchas and where to look in the source

Read this before finishing any non-trivial Relatude.DB answer. These are the things that actually bite people — most produce silently wrong behaviour rather than an error, which is why they are worth checking against deliberately.

## Modelling

- **`Reference`/`References` `foreach` yields nothing unless preloaded.** Use `.Get()` / `.TryGet(out …)` for lazy access, or `.Preload(...)` in the query. This is deliberate — it makes accidental N+1 loads impossible.
- **Never construct a `NodeMeta`.** Default it to `NodeMeta.Empty` and treat it as read-only.
- **Prefer interfaces.** No boilerplate, no parameterless-constructor rule, no initialisation to forget — and multiple inheritance, which classes cannot give you.
- **Put property attributes on the interface, not on the class implementing it.** A property is defined once, on the type that first declares it; attributes anywhere else are ignored.
- **Two parent interfaces may not declare the same property name.** Keep facet interfaces disjoint, or hoist the shared member into a common base interface.
- **Property overriding is not supported.** You cannot redeclare a property further down the hierarchy to change its attributes.
- **Nullable value types are not supported.** No `int?`, `DateTime?`, `GeoCoordinate?`. Use the type's empty/default value — that is exactly what `GeoCoordinate.Empty` and `FileValue.Empty` are for.
- **A parameterless constructor is mandatory** on every non-interface, non-`[Exclude]` node type.
- **Initialise every reference type on concrete classes** — `string.Empty`, `FileValue.Empty`, `NodeMeta.Empty`, `[]`, `new()`. On interfaces these are getter-only; the proxy handles it.
- **Relations are not foreign keys.** No `VenueId` property. Declare the relation class and expose the nested property types.
- **Relation lists are ordered, per side.** `Relate` appends to the bottom; relating an already-related pair **throws**, as does unrelating a pair that is not related. Change position with the `MoveRelation…` / `SetRelationOrder` methods, never by un-relating and re-relating. In a many-to-many relation each side is ordered independently.
- **Ordering is not a reason to choose `References<T>` over a relation.** Relations preserve order too, and add reorder operations. Duplicates and the absence of a reverse index are what distinguish references.
- **`SetRelationOrder` reorders only.** The ids you pass must be exactly the currently related ids — it will not add or remove.
- **Embedded objects are owned.** They live and die with the parent. To share a sub-object, promote it to a node type with a relation, or keep it once in an `EmbeddedOne<T>` of a node of its own and add a mirror of it to each list (`AddMirror`).
- **`[EmbeddedMapProperty(KeyProperty = …)]` requires the named property to exist on the value type** and to match the map's key type.
- **You cannot read an embedded map by key until the parent is persisted.** Before insert, only `Add` is safe.
- **Pin `[Node(Id = …)]` and `[Relation(Id = …)]` early.** Without them the id is a hash of the full type name, so a rename or namespace move creates a new, empty type.
- **A node's name is `IName.Name` and nothing else.** A `Name` or `Title` a type declares itself is an ordinary property, which the admin UI, GraphQL's `name` and facet labels ignore (the datamodel editor warns `own-name`). Inherit `IName`, keep the values already stored with `[FormerProperty("<old property id>", nameof(IName.Name))]` on the type, and keep `IName` in the datamodel (`dm.Add<IName>()` or `dm.AddNamespace<ISystemUser>()`), or every type inheriting it fails the build.
- **On engines up to 1.1.7.25-alpha, `[FormerProperty]` does not reach the index.** Nodes read their old values as `Name`, but the `IName.Name` index, which existed and was current before the move, never gets them: `Where(n => n.Name == …)` finds nothing for the moved types and `OrderBy(n => n.Name)` throws `KeyNotFoundException: Id … is not present in index 'decb9830-…'`. Later engines key an index by the old ids read as its property and refill it at the next open. On an older engine, give the value index engine a new id in the settings (`ValueIndexes[].Id` and `DefaultValueIndex`): a new engine is empty, so every value index is read from the log at the next open, and text and vector indexes are left alone.

## Geo

- **`GeoCoordinate.Empty` never matches `IsWithin`** and every distance to it is infinite.
- **Never `OrderBy` a `GeoCoordinate`.** Z-order is not proximity. Filter by radius, then sort by `DistanceTo` in memory on the materialised page.
- **Coordinates snap to a ~1 cm grid on construction**, so a value you store and read back is equal — but not bit-identical to arbitrary-precision input.

## Querying

- **Filter, sort and facet only on `Indexed = true` properties.** Everything else scans.
- **Prefer builder methods over LINQ on the result set.** The result set is already materialised, so LINQ on it runs in your process.
- **Use `Page(p, n)`, not `Skip().Take()`**, so you get `TotalCount` for free.
- **Use `Count()` on the builder, not `Execute().Count()`.**
- **Use `SelectId()` when you only need ids.**
- **`Query<T>()` includes subtypes by default.** That is the feature that makes facet-interface queries work — and the thing to remember to narrow with `WhereTypes` when you want one type only.
- **`Include` filters never shrink the main result set** — parents with zero matching children still come back.
- **`Traverse` and `ShortestPath` only work over relations**, not references or embedded data. Needing traversal is your signal to model the link as a relation.
- **Only the `&&` conditions of a `Where` go to the indexes on their own.** Of conditions joined by `&&`, the ones an index can answer filter first, and the rest are evaluated row by row on the narrowed set. An `||` with one unindexed side is evaluated row by row as a whole. So is a `Where` mixing indexed and unindexed conditions when the context reads unpublished content or selected revisions: there the rows are drafts, and the indexes hold what is published.
- **Text matching in a query is ordinal.** `StartsWith`, `Contains` and `==` on a string all compare by code unit, so case matters. Passing a `StringComparison` is rejected rather than ignored — only `Ordinal` is accepted.
- **`PrefixSearch` / `InfixSearch` are not what `StartsWith` / `Contains` use.** Those two flags allow `term*` and `*term` wildcards inside a *search*; the `StartsWith` and `Contains` query methods work off the value index and need only `Indexed = true`.
- **`MatchesSearch` is the one filter with no unindexed fallback.** It needs `IndexedByWords = true` (or `IndexedBySemantic = true`) on that property and throws a message naming the fix otherwise — a search cannot be reproduced row by row. It also matches indexed *words*, so `MatchesSearch("proof")` will not find "waterproof" while `Contains("proof")` will.
- **A type with no text index is never found by `WhereSearch` or `Search`, and nothing throws.** With `EnableTextIndexByDefault` off, only types with `[Node(TextIndex = BoolValue.True)]` are searched. The database's log warns once a type. Check this first when a search is empty.
- **A property's own word index is written in the transaction; the node's combined text index usually is not.** So `MatchesSearch` sees a node as soon as `Insert` returns, while `WhereSearch` can miss it until the background text-indexing queue catches up — unless the node type sets `InstantTextIndexing = true`.
- **`db.Context.Admin()` bypasses ACL filtering.** Trusted server code only — never hand it to a request handler.
- **Writes are checked against the context's user, as a whole.** A change needs the node's edit group (node meta → type `DefaultEditAccess` → its collection's `DefaultEditAccess` → `DefaultWriteAccess`), and its publish group as well when readers would see it: a plain node's values, a published version, publishing, release/expiry, deleting a published node, its access groups. A link needs edit access to either end, and the relation's own `[Relation(WriteAccess = "…")]` group when it names one: who is in which group is the administrators' to change, so link users to groups through `Admin()`. A property's own `WriteAccess` group guards new values of it; only administrators change `UserType`. One refused change throws `WriteAccessException` and nothing of the transaction is written. Administrators, `Admin()` and the engine's own indexing and file upkeep are not checked; a store made by hand writes as anonymous, so seed through `Admin()`. To offer only what a user may write, ask `Datastore.GetWriteRights(id, ctx)` / `GetTypeWriteRights(typeId, ctx)` (null from a remote store); the write is checked whatever they said.

## Files and media

Full treatment in `files-and-media.md`.

- **A file can only be uploaded to a node that is already stored.** `FileValue.PropertyPath` is `null` before that, and every upload overload throws on it. Insert, re-read the node, then upload.
- **`GetUrl` throws when the file slot is empty.** It reads the `FileValue` to build the file name and version id. Guard with `if (!file.IsEmpty)`.
- **`GetUrl(…, absolute: true)` throws `NotImplementedException`** in the current `DefaultUrlProvider`. Build absolute URLs by prefixing the relative one.
- **Pass `Path + QueryString` to `TryParseUrlForContent`, not `Path`.** The whole addressing payload lives in the query parameter, so parsing the path alone silently matches nothing.
- **File conversion is asynchronous.** Check `IsFileReady(path, adj, requestIfNot: true)` rather than assuming a generated URL is immediately serveable. From a web request, pass `firstInQueue: true` (here and in the media middleware's `TryParseUrlForContent`) so it starts ahead of conversions queued in the background.
- **A variant that is not ready serves a generated status placeholder, not an error.** So an HTTP 200 does not mean you got the file — honour `UrlContent.Cacheable`, and never cache a `false`.
- **The `FileAdjustment` is the conversion cache key.** Every field is hashed into it, so a one-pixel difference is a new conversion and a new cache entry. Use a few presets rather than adjustments built from request parameters, and turn on `HashPropertyUrls` in production so only URLs your code signed are served.
- **Conversion needs no registration.** Every store converts JPEG, PNG, WebP, GIF and BMP pictures, and video with FFmpeg, which it downloads the first time it is needed; a server that cannot download it needs FFmpeg on its PATH. `options.FileConverters.Add(...)` adds formats, such as AVIF with `SkiaImageConverter`; a format no converter reads returns "No converter available".
- **`FileType` and `Format` are derived from the file name**, not from the bytes. A wrong extension routes the file to the wrong converter.
- **Multipart chunks must be appended in order**, one at a time per upload id. The session lives in memory on that store instance — so no load balancing across instances mid-upload — and expires after 10 minutes idle.
- **Only file stores implementing `IFileStoreMultiPartSupport` accept chunked uploads.** Check `FileStoreSupportsMultipartUploads` first; otherwise you get "File store does not support multipart upload".
- **Your media middleware must fall through.** The default URL root is `/`, so it sees every request; register it before `UseStaticFiles()`, so database content wins over a file of the same name in `wwwroot`, and always call `next` when `TryParseUrlForContent` returns `false`.

## Operational

- **Writing many addresses one at a time costs a URL check each.** Each write of a node with an address checks its URL is unique, finding the nodes that could share it from the top of the tree down (a few steps for each level of the URL, however many nodes hold the address). For a whole copied branch, insert the nodes without addresses and give them their addresses with one `td.SetAddresses(nodes)`, top first: a node under a parent the same call addressed is compared with its siblings alone, and what the checks read is kept for the call.

- **Take a backup from the admin UI before upgrading.**
- **`UseRelatudeDB()` goes after your own `UseCors` / `UseHttpsRedirection` / `UseAuthentication`.**
- **Call `UseRouting()` yourself, after `UseStaticFiles()`, when the app maps a catch-all route** such as `MapFallbackToFile` for a single page client. `UseRelatudeDB()` registers endpoints, so `WebApplication` inserts routing at the very start of the pipeline unless the app calls it: the catch-all then matches before the static files are reached, and `UseStaticFiles` skips itself whenever an endpoint is already selected. The symptom is the client's own js and css arriving as `index.html` with `Content-Type: text/html`, and a blank page.
- **No admin user is created for you, and no credentials are printed anywhere.** Set `MasterUserName` / `MasterPassword` in `relatude.db.json` or — better — in the `RelatudeDB` configuration section (user secrets, environment variables); the stored user name must be lowercase. Set `TokenEncryptionSecret` too, or every restart logs everyone out.
- **A missing `relatude.db.json` is created from a default that points at the bundled demo model.** A store full of `Relatude.DB.Demo.Models` types means the file was never configured.
- **`relatude.db.json` lives in `Relatude.Settings/`, not beside the app.** A file in the app folder itself (or in `Relatude.Settings/db/`) is from an older version and is moved at the next start; if `Relatude.Settings/relatude.db.json` already exists the old file is ignored (with a start-up warning), so edit the new one. A csproj item or deployment script naming the old path no longer matches.
- **The admin UI saves into `relatude.db.overrides.json`, not `relatude.db.json`** (kept with the default database's files, by default `relatude.db/overrides/relatude.db.overrides.json`; moving that database's folder by hand in `relatude.db.json` means moving this file too). A value changed there beats the same key in `relatude.db.json`, even after a deploy changes it - check the settings page's *in overrides* marks, or move the entries into `relatude.db.json` from its Overrides dialog (which rewrites that file and drops its comments).
- **Any setting can be overridden from the `RelatudeDB` configuration section** (appsettings, `appsettings.{Environment}.json`, environment variables, user secrets), and overridden values are stripped before saves so they never land in `relatude.db.json`. Consequences: an admin-UI edit to an overridden key does not stick, overlays cannot remove elements or set null, and unknown keys are startup-log warnings — see `configuration.md`.
- **Values set in `OnServerSettingsInit` and the other settings callbacks are never saved**, and the settings pages lock them: the callback runs again at every start. Secrets still belong in the configuration section rather than in code.
- **Every class and interface in a `…Relatude.Models` namespace of the app becomes a node type.** The server adds them by convention, so a view model or helper put there joins the datamodel. And inside such an app the word `Relatude` in the app's own namespaces means `MyApp.Relatude`: a `using Relatude.DB…;` inside a namespace, as Razor Pages and Blazor components write it, and a full name such as `Relatude.DB.Nodes.NodeStore` written in code fail to compile. Write `@using global::Relatude.DB.Web` and `global::Relatude.DB.Nodes.NodeStore`.
- **A type moved to another namespace loses its nodes unless its id is pinned.** Ids are derived from the full name; pin `[Node(Id = "…")]` (relations `[Relation(Id = "…")]`) to the id the admin UI shows before moving models into `Relatude.Models`.
- **Startup lifecycle callbacks never crash the server.** Exceptions inside `OnStoreInit`, `OnDatamodelInit` and friends are caught and written to the startup log, so a callback that did nothing looks like a no-op.
- **Seed in `OnStoreOpenBackground`, not `OnStoreOpen`** — the latter blocks the store from opening.
- **Datamodel source namespaces match exactly, not by prefix.** The kinds are `CompiledTypes` and `RuntimeTypes`; the older names `TypeReference`/`AssemblyNameReference` and `TextFiles`/`JsonFile`/`CSharpCodeFile` still read, `TypeNameReference` does not. A settings file's `TypeReference` is rewritten to `CompiledTypes` on load, and its file-based sources (and the removed `FileFormat` key) are dropped — a model kept in files has to be added again as a `RuntimeTypes` source.
- **What the admin UI saves stays on that installation.** Settings, model changes, custom log definitions and GraphQL endpoints changed in the admin UI go into `overrides/` on the database's storage (`Relatude.Data/overrides/`), not into source control. To ship them, use **Save to project** on a development machine (beside Save, in a value's tag, or from **Changed here** at the top right): it takes them to `Relatude.Settings/[ShortName]/` (`relatude.db.json`, `datamodel.json`, `logs/`, `graphql/`), to commit. On a deployed server those files are the deployed copy, which the next deployment replaces: use **Download for the project** there. Keep `ShortName` in `relatude.db.json`: the project's files of a database are found by it, and one saved from the settings page (on one installation only) makes that installation read other ones.
- **`DBAdminUIUrlPath` in the settings file overrides the path passed to `UseRelatudeDB()`.**
- **Reverting is destructive and global.** `RollbackRevertWindow` / `DeleteTransactionsAfter` permanently delete every transaction after the target from the log — including concurrent writers' transactions in that range — and files uploaded by deleted transactions stay behind in the file store as orphans. Prefer a revert window over a bare `DeleteTransactionsAfter`: inside a window rollback needs no index rebuild; outside one, everything persisted past the target is rebuilt from the log. Closing the store ends an open window as a *commit*, and hot-swap log rewrites (auto truncate) are refused while a window is active.

## Where to look in the source

The public documentation is thin and the API can change between versions. **When something disagrees with the installed build, the source wins** — it is small and well commented. Point users here rather than guessing.

| Topic | Source path |
|---|---|
| Attributes | `src/Relatude.DB.NodeStore/Nodes/Attributes.cs` |
| Node names (`IName`, `NodeName`, `[FormerProperty]`) | `src/Relatude.DB.NodeStore/Native/Models/Models.cs`, `src/Relatude.DB.Model/Datamodels/NodeName.cs`, `readFormerProperties` in `src/Relatude.DB.NodeStore/Datamodels/BuildUtils.cs` |
| How types, inheritance and properties are built | `src/Relatude.DB.NodeStore/Datamodels/BuildUtils.cs`, `BuildUtilsProperties.cs` |
| Proxy / interface generation | `src/Relatude.DB.NodeStore/CodeGeneration/InterfaceGen.cs`, `ModelGen.cs` |
| Server wiring and the admin UI | `src/Relatude.DB.NodeServer/`, `src/Relatude.DB.UI/` |
| `ServerOptions`, startup order, lifecycle events | `src/Relatude.DB.NodeServer/NodeServer/RelatudeDBServer.cs` |
| `relatude.db.json` shape and loading | `src/Relatude.DB.NodeServer/NodeServer/Settings/`, `ISettingsLoader.cs`, `Defaults.cs` |
| Engine knobs per store | `src/Relatude.DB.DataStoreLocal/DataStores/SettingsLocal.cs` |
| Datamodel sources | `src/Relatude.DB.NodeServer/NodeServer/DatamodelSource.cs`, `NodeStoreContainer.cs` |
| Relation bases and One/Many properties | `src/Relatude.DB.NodeStore/Nodes/Relation.cs` |
| `Reference<T>` / `References<T>` | `src/Relatude.DB.NodeStore/Nodes/Reference.cs`, `References.cs` |
| Full query surface | `src/Relatude.DB.NodeStore/Query/IQueryOfNodes.cs` |
| Facets | `src/Relatude.DB.NodeStore/Query/QueryOfFacets.cs`, `ResultSetFacets.cs` |
| Pivot tables | `src/Relatude.DB.NodeStore/Query/QueryOfPivot.cs`, `src/Relatude.DB.DataStore/Common/Pivot.cs`, `src/Relatude.DB.DataStoreLocal/Query/Data/NodeCollectionData.Pivot.cs` |
| GroupBy (LINQ-shaped grouping on the pivot engine) | `src/Relatude.DB.NodeStore/Query/QueryOfGroups.cs` (translation, `Bucket`, `GroupKey`, `NodeGroup`), `groupby` in `src/Relatude.DB.DataStore/Query/Parsing/Expressions/BuildMethod.cs` |
| Store & transactions | `src/Relatude.DB.NodeStore/Nodes/NodeStore.cs`, `Transaction.cs` |
| Reverting (revert window, DeleteTransactionsAfter) | `src/Relatude.DB.DataStoreLocal/DataStores/DataStoreLocal.Revert.cs`, `src/Relatude.DB.DataStore/DataStores/Reverting.cs` |
| `GeoCoordinate` and spatial indexing | `src/Relatude.DB.Common/Common/GeoCoordinate.cs`, `GeoSpatial.cs` |
| `FileValue` | `src/Relatude.DB.Common/Common/FileValue.cs` |
| File adjustments and conversion | `src/Relatude.DB.DataStore/FileConversion/` |
| URL building and parsing | `src/Relatude.DB.DataStoreLocal/Web/DefaultUrlProvider.cs`, `src/Relatude.DB.DataStore/Web/` |
| Upload, download, multipart sessions | `src/Relatude.DB.DataStoreLocal/DataStores/DataStoreLocal.Files.cs`, `DataStores/Uploads/` |
| File stores | `src/Relatude.DB.FileStorage/DataStores/Files/` |
| Serving files over HTTP | `src/Relatude.DB.Web/Web/FileHandler.cs` |
| A working model | `src/Relatude.DB.NodeStore/Demo/Models/DemoArticle.cs` |
| A working web app: middleware, media URLs, chunked upload | `examples/Website.Simple/` |

Repository: https://github.com/Relatude/Relatude.DB
