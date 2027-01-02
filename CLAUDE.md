# CLAUDE.md

Guidance for Claude Code (claude.ai/code) in this repository.

## What this is

Relatude.DB, an in-process object-oriented graph database for .NET 11, and the packages around it. The engine is in
`src/` (`Relatude.DB.NodeStore`, `DataStore*`, `Model`, `TextIndex`, `VectorIndex`, …); `Relatude.DB.NodeServer` hosts it
in ASP.NET Core with the admin UI (`src/Relatude.DB.UI`, built into `NodeServer/ClientUI`); `Relatude.DB.Console` is the
`relatude` command line tool and its project templates; `Relatude.DB.Web` is the layer sites are built on;
`Relatude.DB.Agents` has the tools AI agents get.

```bash
dotnet build Relatude.DB.slnx
```

The skills in `.claude/skills/` (mirrored in `.agents/skills/`) are the API guides: `relatude-db` for the database,
`relatude-web` for sites. The manual is `docs/manual.md`; `python docs/generate-manual-html.py` renders it into
`docs/manual.html` after an edit.

An installation's folders below its root data folder are `Relatude.Settings/` (settings, `relatude.db.json`, part of the
application), `Relatude.Data/` (the database, never committed or deployed) and `Relatude.Data.Temp/` (scratch). A
site's own models go in `Relatude.Models/` (namespace `<Site>.Relatude.Models`).

## Conventions the server applies

- **Models by convention.** At start the server adds to every datamodel the types of the application's own assembly in
  a namespace with the parts `Relatude.Models` or `Models.Relatude` next to each other, after at least one part of the
  application's own (`DatamodelExtensions.IsModelNamespace`, `AddModelsByConvention` in
  `src/Relatude.DB.NodeStore/Datamodels/DatamodelExtensions.cs`; called in `RelatudeDBServer.RaiseEventDatamodelInit`
  after the sources and before `OnDatamodelInit`, off with `ServerOptions.ModelsByConvention = false`). The
  application's assembly is found by `IHostEnvironment.ApplicationName`, else the entry assembly; a test host whose
  application name names no assembly gets none, so tests add their types themselves.
- **Installation folder names.** `InstallationFolders` (`src/Relatude.DB.IO/IO/InstallationFolders.cs`) names
  `Relatude.Settings`, `Relatude.Data` and `Relatude.Data.Temp`, and finds each folder whatever the case of its name,
  renaming nothing: installations made before the names were capitalised keep `relatude.settings` and `relatude.data`,
  which a case-sensitive file system would not find under the new names. Defaults are in
  `src/Relatude.DB.NodeServer/Defaults.cs`. A relative path in the settings whose first folder is one of the three is
  resolved the same way (`InstallationFolders.Relative`/`PathIn`): in `IOSettings.Create`, the index, AI-cache and queue
  folders, the settings overrides fallback, the installation id fallback and the runtime types default folder. A new
  place that builds such a path from settings must go through it too.
- **Generated classes live in flat namespaces.** The store's generated interface implementations (`__X`) and mappers
  are in one namespace per model namespace, `__rdb_<namespace with dots as underscores>`
  (`InterfaceGen.GeneratedNamespace`; mappers one `_` more). Generated inside the model's own namespace, fully written
  names such as `Relatude.DB…` resolved to the site's own namespace whenever a part of the model namespace is named
  like a root namespace (`Site.Relatude.Models`), and the store did not compile.
- **Model code is written with full names from the root.** `ModelGen` (`relatude codegen`, `relatude validate`'s
  check, the model editor's C# and runtime types) writes every full type name as `global::…` (`global`,
  `qualified`), and in defaults written as code only the engine's names (`globalDefault`, as `DateTimeKind.Utc`
  must stay as written), for the same reason: the code goes in the model's own namespace.
- **The tool finds them too.** Without `--namespace`, `--assembly` or `--source`, `relatude` adds to the settings'
  datamodel sources the convention's types of the project's build output (`ModelSource.AddByConvention`; the dll
  by the project's `<AssemblyName>`), with `AddCmsContentModel()` or `AddWebModel()` before them when the project
  references Relatude.CMS or Relatude.DB.Web, as the site adds them in code. `--no-convention` leaves them out.

- **A file the database keeps is described.** `SystemFiles` (`src/Relatude.DB.IO/IO/SystemFiles.cs`) has every kind of
  file in a storage, and in `Relatude.Settings` and `Relatude.Data`, with a name and a purpose of one line, told by its
  key; the admin UI's Files page shows them in the Type column (`io.fileTypes`, by the name, so a name has one purpose).
  A new file the engine or Web writes gets an entry there; a library built on them describes its own with
  `SystemFiles.Add` and `AddSettings`, as the CMS does in `CmsStorageFiles` (`SystemFilesTests`,
  `CmsStorageFilesTests` in the CMS repository).

Tests for the server's convention, folder names and generated classes are in the CMS repository:
`Relatude.DB.Tests/Server/ModelsByConventionTests.cs`.

## Writes and transaction plugins (`Transaction.Plugins.cs`, `UIQuery.cs`)

- **Every write through `NodeStore` runs the plugins**, `…Async` ones too (1 Jan 2027, as the owner asked; tests: `TransactionPluginTests`,
  `UIQueryPluginTests` in the CMS repository's `Relatude.DB.Tests`). Until then async writes skipped them, and with them all the admin UI wrote: a
  redirect made there had no key and answered 404.
- **The admin UI writes a node's values in one action** (`UpdateProperties` by ids), a restored version's too, as a plugin that works out one value from
  two sees an action at a time.
- **The address is on the Meta tab** (`saveMeta`, `addressOf`): one given by hand turns `AutoAddress` off, and the answer says the address when the store
  kept another, as one that is taken gets a number.
- **A new page's address follows its name, and a moved page's is checked where it came**, in the admin UI and in the agents' `node_write` (`PageAddresses`;
  1 Jan 2027, as the owner asked). The store does neither by itself: a move is a link, so whoever writes one adds `CheckAddresses` to the same
  transaction. Which links move a page is the URL manager's to say (`IUrlManager.IsParentRelation`), so a manager that wraps another forwards it.
  Of two moved at once to the same place, either may get the number.

## A type that replaces another (`NodeTypeModel.ReplaceType`)

`[Node(ReplaceType = "…")]` on a type names, by id or name, the type it takes the place of where nodes are made
(12 Dec 2026). Facts that shape the code (tests: `ReplaceTypeTests` in the CMS repository's `Relatude.DB.Tests`):

- **Resolved when the model is initialized** (`Datamodel.resolveReplacedTypes`, `TryFindReplacedType`: a Guid, a full
  name, else a short name one type has): the replacing type must inherit the replaced one, a type is replaced once
  at most, both inner node types or neither, never the base type; each broken rule throws, so the database does not
  open, and `DatamodelValidator.checkReplacedType` says the same as the issue `bad-replaced-type`. Not for a value a
  database's overrides gave: `resolveReplacedTypes` skips that override with a notice (`OverrideNotices`, logged as a
  warning at open and listed by the datamodel editor) and the type goes back to what its code says
  (`_replaceTypeBeforeOverride`, kept by `setOverridden`), one override at a time until the rest hold. A chain is followed
  to its end: `Datamodel.ReplacementOf(typeId)`, `NodeTypeModel.ReplacedByTypeId` and `ReplacesTypeId` (fields, as
  get-set properties are serialized).
- **Where it is applied.** `NodeMapper.NewObjectFromType` (so `Create<T>`, `CreateAndInsert<T>`) makes the
  replacement's object; `ActionConverter.asReplacement` retypes a node inserted or upserted as new (after the ids are
  set on the node as given, which its caller reads them from); `ChangeType` to a replaced type goes to its
  replacement; an update whose node is of a replaced type while the stored one is its replacement keeps the stored
  type (an object made with `new`, inserted and written again). The admin UI's new node resolves it too. New inner
  nodes are left as given.
- **Presentation-like.** The type's own (`OverrideScope.ThisType`), overridable (empty text for none), out of the
  state checksum, the datamodel editor's *Replaces type* under *Editing*, written by `ModelGen`.

## Users are the administrators' (`ISystemUser`, inherited type access)

`ISystemUser` names the administrators for reading, edit view, editing and publishing, in code (28 Dec 2026, as the owner
asked: until then users were everyone's to read, held back only by having no page). Facts that shape the code (tests:
`UserAccessTests`, `GraphQLReadAccessTests` in the CMS repository's `Relatude.DB.Tests`):

- **A type's access defaults are inherited** (`Datamodel.resolveInheritedAccess`), or a site's `IWebUser` would not have
  them: the closest base type with one wins, and where bases disagree it is the administrators, with a notice. Ask
  `NodeTypeModel.EffectiveReadAccess` and the like, never `DefaultReadAccess`, which is the type's own alone.
- **Code that makes or reads users needs an administrator's store**: a server's own, `RelatudeRequest.AdminDB`, or
  `db.Context.Admin().Create()`. A store made by hand writes as anonymous and is refused. `RelatudeRequest.User` reads
  the visitor's own node that way. Groups and cultures are still everyone's to read.
- **A user with no `UserType` is anonymous**, whoever signed in, so it is no member either.
- **A GraphQL endpoint without keys** runs as its own `ReadAs` and `UserId`, anonymous when nothing is said; with keys
  each key says. Mutations write as the same reader (`GraphQLEndpointServer.OptionsFor`), through the `NodeStore` so
  plugins see them; only the admin UI's *Try it* and *Explorer* tabs run as the master admin. A whole-datamodel endpoint leaves out users,
  groups and cultures and an application's own kinds of them (`GraphQLEndpointDefinition.IsSystemType`) unless it
  includes the system types; a kind of collection stays in, as a website's home page is one.

## Who may link (`RelationModel.WriteAccess`)

A link takes edit access to one of its two nodes, and the relation's own group where it names one,
`[Relation(WriteAccess = "…")]` (31 Dec 2026, as the owner chose; tests: `RelationWriteAccessTests` in the CMS
repository's `Relatude.DB.Tests`). Facts that shape the code:

- **`UsersToGroups` and `GroupsToGroups` are the administrators'**: with the one-node rule alone, a user who may edit
  their own node could put themselves in any group. So code that sets memberships needs an administrator's store.
- **On the relation, never on its ends**, as a link is written from either end or neither. `WriteAccess` on a relation
  property is not checked: it is a notice (`OverrideNotices`), and the datamodel editor does not offer it there.
- **A link that goes with a deleted node** does not take the group; one of a node made in the transaction does.
- Out of the state checksum, so it rebuilds nothing.
- **A database can override it** (1 Jan 2027, as the owner asked; `DatamodelOverrides.Relations`, `RelationOverride`; the empty id is no
  group). In the two files' code and the admin UI an entry of a relation is one with `OfRelation`, its id where a type's is.
- **The limits of a relation** (`MaxCountTo`, `MaxCountFrom`, `DisallowCircularReferences`) can be overridden too (the same day; tests:
  `RelationLimitTests`). They are for new links alone: `Relation.canAdd` is told `isNew`, and a link read from the log or put back by a transaction
  undone is not. Keep it so: until then a tighter limit in code lost links as the log was read again, without a word, and not only those of nodes with
  too many, as a node may have had more for a while.
- They are in every state file as the code says them, so the checksum writes the code's (`RelationModel.LimitsInSource`) where a database overrides one.
- **The editor refuses one that existing links break** (`DatamodelValidator.checkRelationLimits`, by `IDataStore.GetRelationLimitBreaks`). That is for
  clarity, as nothing would be lost: a deployed file is not asked about.
- **`MaxCountTo` is targets per source**, `MaxCountFrom` sources per target. What they come to in a kind is `Relation.MaxCountsOf`, and the form shows only
  those that mean something there (`relationFields`).
- The CMS's `GuardSites` stays: a site's administrators differ from site to site, which one fixed group cannot say.

## Rules for what goes where (`RelationRules.cs`, `Datamodel.RelationRules.cs`)

Which nodes one of a type may be linked to at a relation's end, and which by itself, as text (31 Dec 2026; the manual's
§9.2; `plans/relation-rules.md` in the CMS repository has the plan; tests: `RelationRulesTests` in its `Relatude.DB.Tests`).
Facts that shape the code:

- **The engine holds nobody to them**, as the owner chose: they are for the application. Do not add a check to a commit.
- **Set on an end, seen from a type**: `RelationPropertyModel.Rules`, or `PropertyOverride.Rules` on an end a type inherits
  (scope Inherited). `ThisIsTarget` is the property's `FromTargetToSource`.
- **Read as the model is initialized** (`resolveRelationRules`, last, as a relation's ends are settled only then). A mistake
  in code throws `RelationRulesException` with every one of them and where it is, which the datamodel editor shows at the property. One
  in a database's override is skipped with a notice, and the code's text is back (`_rulesBeforeOverride`).
- **A Guid is a node and a name a type**, always. The words `for`, `default`, `via` and `none` are taken in any case, so a type
  with such a name is written with its namespace.
- **`Datamodel.IsPartial`** is a model of one source alone, as the editor's check of written code reads it: rules may name types it lacks,
  so they are not read.
- Out of the state checksum, also where a type's `PropertyOverrides` hold nothing else (`DatamodelJson.withoutRules`).

Where they let a node go is `GetRelationPlaces` and `FitsRelationRules` (`DataStoreLocal.RelationRules.cs`; tests: `RelationPlacesTests`):

- **No node is read**: ids, metas and the relation's index alone. Keep it so, as a tree asks about every branch it opens.
- **A call looks at 20,000 nodes at most** (`PlacesLookedAt`), found or not, so it is quick in a tree of a million and the caller goes on from `Next`.
  Counting every place, as it did first, took 30 to 250 ms with some hundred thousand of them. Do not put a total back.
- **The site in a tree is the closest one above**, not the collection a node names: the million parts of SpokeWorks name none.
- **Rights are those of the write itself** (`validateWriteAccess`), the links that give way to a new one too. A change there is made here as well. The
  test with made-up trees writes what it was told, as the user, and says when the two differ.
- **`GetRelationsOutsideRules`** finds links that are there against a rule, by the type's own end alone: a rule at the other end is found from there. A million pages in 0.2 s.
- **All three take other rules than the model's** (`rules`, from `Datamodel.TryReadRules`), which may name types and relations the store does not have. So nothing
  in `PlaceFinder` may look one up in `_definition` without a test.
- **`RelationRuleWords` is the one wording** (*An Article goes in a News section.*), for the editor here and for the CMS's refusals and wizard. `ModelNames` is
  what people call a type or property.

The rule editor (`components/RelationRules.tsx`, its logic `server/relationRules.ts`; `UIDatamodel.Rules.cs`; tests: `UIRelationRulesTests`, and
`relationRules.test.ts` in Relatude.CMS.UI):

- **The text is what is edited.** The form writes text and never reads it: `datamodel.rulesCheck` answers the statements taken apart, the sentences and
  what they come to. So a new sign in the text is one change in the parser and one in the form.
- **The draft is sent only while it differs** from what the database runs with (`EditorContext.draft`), as a model can be megabytes. The text asked about is taken
  out of it first, or a draft with a mistake in it could not be mended.
- **What the form cannot make is kept**: an `&` is shown and changed as text.
- **What the type goes by when nothing is said** is `below` in the dialog: what it inherits, and under an override what its own source says. Where that is
  something, *Anywhere* has to be written as `*`, or the override says nothing and the code's rules stay.
- A relation's form edits the rules at both its ends through the property form's own `propertyOverrides`, so a change goes to the same place from either.
- Counting takes 0.4 s at most, and says so when it did not get through.

## Access by collection (`NativeModelStore`, `NodeIds.cs`, `DataStoreLocal.WriteAccess.cs`)

A collection names default groups for the nodes in it (20 Dec 2026, for the CMS's sites, as the owner chose over
groups stamped on every node). Facts that shape the code (tests: `CollectionAccessTests` in the CMS repository's
`Relatude.DB.Tests`):

- **The order.** A right is the node's own group, else its type's default, inherited (`[Node(DefaultEditAccess = "…")]`,
  `NodeAttribute`'s four strings, `BuildUtils.groupOf`), else its collection's (`ISystemCollection.DefaultReadAccess`,
  `DefaultEditViewAccess`, `DefaultEditAccess`, `DefaultPublishAccess`, Guids marked `UserGroup` with the
  administrators' `WriteAccess`; property ids in `NodeConstants`), else the database's. Reads: `NodeTypesByIds.MayRead`
  and `OpenByDefault`. Writes: `defaultGroup`, `groupsOf`, `mayCreate` in `DataStoreLocal.WriteAccess.cs`, and
  `GetTypeWriteRights(type, collection, ctx)`.
- **Kept by `NativeModelStore`** with each collection (`NativeSystemCollection.Access`, a `CollectionAccess`), read
  from the collections' nodes at open (`ReadCollectionAccess`, as the state file does not hold the groups), and
  published as one `CollectionAccessMap` in a volatile field that is null while no collection names a group
  (`CollectionAccess`). So a read costs one volatile read and a null test more, and nothing is looked up, until a
  collection names one.
- **Settled only when they change.** A write of a collection marks the access unsettled; `SettleCollectionAccess`
  rebuilds the map and, only when it differs (`SameAs`), drops the cached id sets
  (`NodeTypeIndex.AccessDefaultsChanged`). A collection saved with the same groups drops nothing.
  `SettleCollectionAccessIfUnsettled` runs after a transaction and after one that failed.
- **A node put in another collection** is checked as one made there (the edit group, and the publish group for a
  published node, of the collection it goes to), and `CollectionId` is one of the access fields (a change readers
  see), where collections name groups.
- **Benchmarks** (CoreBenchmarks, memory, 100,000 nodes, the old and the new engine in alternating order, four
  rounds): every `get.id.*` test at par or a little faster, inside the noise. Run them in alternating order: a
  comparison that always ran one build first showed a 20% difference that was the order's.
- The admin UI's node meta says `collection` as where a group comes from (`UIQuery.accessView`).

## The order cultures fall back in (`NativeModelStore`, `CultureFallbackOrder`)

Which version a reader is given when a node has none in the reader's culture (20 Dec 2026, as the owner asked: an
order set for the installation and for a site). Facts that shape the code (tests: `CultureFallbackOrderTests` in the
CMS repository's `Relatude.DB.Tests`):

- **Two orders, kept apart.** `NativeModelStore._cultureOrder` is the order the cultures were made in, never changes
  for a culture, and is what the indexes are filled by (`Definition.GetCulturePriority(cultureId)`, in
  `iterateRevisionIndexes`, and `UtilsText`): a node must leave the indexes with what it went in with. The order a
  reader falls back in is another, `_fallbackOrder` (a `CultureFallbackOrder`, replaced whole, read without the
  lock): `Definition.GetFallbackPriority(cultureId, collectionId)`, used by `PickBestOuter` in `NodeIds.cs` alone. So
  setting an order changes which version is read and nothing in the indexes: a `Where` or a sort on a property that
  is not culture sensitive still goes by the version of the culture made first. Making the indexes follow would mean
  taking every node with versions in several cultures out and in again when an order changes, at run time and at a
  log replay; it was not built, and the owner chose to leave it so (20 Dec 2026).
- **Where it is set.** `ISystemCulture.Rank` (int; lowest first, cultures with 0 after the ranked ones in the order
  they were made in) is the installation's order. `ISystemCollection.CultureOrder` (Guid[], administrators'
  `WriteAccess`) is a collection's own for the nodes in it: its cultures first, then the rest in the installation's
  order; a list that comes to the installation's order is kept as none. Property ids in `NodeConstants`.
- **Settled only when it changes.** As the collections' access: an update reaches the store as a remove and an add,
  so a removed collection with an order, or a removed culture, marks the order unsettled, and the add settles it
  only when the rank or the list differs (`SettleCultureOrder`, which drops the cached id sets through
  `NodeTypeIndex.AccessDefaultsChanged` only when the order it makes differs, `SameAs`). A site saved with the same
  list drops nothing. Neither value is in the state file: `ReadCollectionAccess` reads them from the nodes at open.
- **Read**: `IDataStore.GetCultureFallbackOrder(collectionId = default)` (a default method answering none, forwarded
  by `DataStoreSession`).
- **Measured** (Release, 40 million calls): the lookup by the order made in 3.4 ns, the fallback lookup 3.8 ns with
  no collection order and 7.2 ns for a collection with its own; a read by id that falls back 282 ns, with the lookup
  called once a published version. Only reads that fall back call it.

## Versions in the bin (`RevisionType.Binned`)

A version thrown away while its node stays (31 Dec 2026, for the drafts of a project discarded in the CMS). It is read
only by a context with `Deleted()`, as a node marked deleted is (tests: `RevisionCultureTests` in the CMS repository's
`Relatude.DB.Tests`). Facts that shape the code:

- **Two places keep to it together**: `isMetaRelevantForContext`, which makes the id sets, and `TryPickBestOuter`, which
  picks the version. With one of them alone a query finds a node it has no version of to show, and throws.
- `GetRevisions` answers every version, those in the bin too.
- **Measured** with CoreBenchmarks' `versions.*` and `get.id*`, old and new engine in turn: no difference beyond that
  between two copies of the same build.

## Relatude.DB.Web (`src/Relatude.DB.Web/`)

Websites on Relatude.DB: the page model, URLs from the page tree, the request as the visitor reads it, rendering pages
by type or template, field marks, HTML utilities and the request timer. MIT, shipped inside the `Relatude.DB.Server`
package. Relatude.CMS (commercial, its own repository) is built on it, so a site made on Web takes the CMS by adding a
package and changing a few calls. Facts that shape the code:

- **Layout.** The sources are in the project's `Web/` folder: `Models/` (`IItem`, `IPage`, `IReusableBlock`, `ISite`, `RTree`,
  `ITemplate` and its kinds, `IWebUser`, `IWebUserGroup`; namespace `Relatude.DB.Web.Models`), `Rendering/`
  (`ContentResolver`, `TemplateRules`, the checks, the route adapters), `Html/`, `RelatudeRequest.cs` (with
  `RelatudeRequestOptions` and `RelatudePrincipal`), `RelatudeField.cs` (the `relatude-for` tag helper),
  `HtmlInjection.cs`, `RequestTimer.cs`, `WebSeams.cs`, `FileHandler.cs` (a file answered with ranges and cache
  headers) and `DynamicImage.cs` (`GetDynamicImageHtml`, namespace `Relatude.DB.Common`, beside `FileValue`). The host
  calls (`AddRelatudeWeb`, `UseRelatudeWeb`, `MapRelatudeWeb`, `AddWebModel`, `AddMvcRendering`, …) are in the global
  namespace; the rendering calls are generic over the builder, so a builder deriving from `RelatudeWebBuilder` gets its
  own type back.
- **Web knows nothing of the CMS.** What the CMS adds to a request goes through optional services in `WebSeams.cs`:
  `IRequestPreviews` (versions, time and older versions a request reads), `IRequestFileReader` (who else may read a
  file a request asks for), `IFieldMarks` (whether a page marks its fields; without one, none is marked) and
  `ITemplateCheck`. Add a seam rather than a reference to anything above.
- **A page's access for its children.** `IPage.ChildrenReadAccess`, `ChildrenEditViewAccess`, `ChildrenEditAccess`
  and `ChildrenPublishAccess` are `Guid`s marked `GuidValueType.UserGroup` (an editing interface offers the groups).
  Web only keeps them: whoever makes a page below one writes them to the new page's meta, as the CMS's `tree.create`
  and `nodes.insert` do.
- **Fields that take no uploads.** `HideUpload` on `[RelationProperty]`, `[ReferenceProperty]`, `[ReferencesProperty]`
  and `[EmbeddedProperty]` and their models (`PropertyOverride.HideUpload`) is presentation like `Display` and
  `AllowInlineEditing`: out of the state checksum, overridable, the datamodel editor's *Hide upload*, written by
  `ModelGen`. An editing interface, the CMS's, then leaves out Upload and From library on the field and takes no
  files dropped on it. `IPage.Parent` says it. `HideUploadTests` in the CMS repository's `Relatude.DB.Tests`.
- **Settings, not content.** `[Node(NoPreview = true, NoCultures = true, NoRevisions = true)]` (`NodeTypeModel`'s
  bools; presentation only: out of the state checksum, overridable, the datamodel editor's *Editing* group) say a
  type's nodes have no page, no languages and one version. A type has one when it or a type it inherits from says so
  (`HasNoPreview`, `HasNoCultures`, `HasNoRevisions`). The engine refuses nothing by them: an editing interface, the
  CMS's, keeps to them. `IInstallation` has all three. `HiddenInCms` (`[Node(HiddenInCms = true)]`, `HasHiddenInCms`)
  is a fourth of the same kind: an editing interface lists the type only among all types, not where it offers content
  to create. It is not `NodeTypeModel.Hidden`, which takes a type's nodes out of queries and the admin UI's query page. The engine's
  `ISystemUser`, `ISystemUserGroup` and `ISystemCulture` and Web's `IDomain`, `IInstallation` and `ITemplate` have it
  (so users, groups and every template kind); `ISystemCollection` and `ISite` do not, as a site's own site type would
  be hidden with them.
- **Sites' roles, design folder and templates.** `ISite.Administrators` and `Editors` (Guids marked `UserGroup`),
  `DesignFolder`, `StartPage` and `HtmlEditorStylesheet` are an administrator's to write (`WriteAccess`), while the
  site's page is edited as any page; `IDomain`, `IInstallation`, `IRedirect` and `ISiteMeta` are an administrator's to
  make and change (`[Node(DefaultEditAccess = …)]`), so code writes them through an administrator's store, as
  `SiteMeta` and `Redirects` do. `ITemplate.Sites` (references to sites; none is every site):
  `TemplateRules.Choose(…, site)` leaves out templates for other sites and takes the site's own before one for every
  site at the same distance; `TemplateRules.SiteFor` looks the page's site up only while some template names one
  (`AnyNamesSites`, kept with the template cache). `SiteRoots` keeps each site's `DesignFolder` in its snapshot
  (`DesignFolderOf`, `DesignFolderOfNode`), and `SiteRoots.Kept(db)` answers the roots a store's URL manager keeps,
  reading nothing, where `Of` reads the sites for a store that keeps none. Web only keeps the roles and the folder:
  the CMS gives them their meaning.
- **Ids are pinned.** Every model type carries `[Node(Id = …)]` and `[FormerName(…)]` naming the full name it had in
  Relatude.CMS (`IWebUser` was `ICMSUser`, `IWebUserGroup` `ICMSUserGroup`), so databases made by the CMS open with
  their data. Never change them.
- **Resolution is lazy and routed.** `ContentResolver` is a singleton whose per-request answer lives in an
  `HttpContext` feature; two dynamic routes share `{**url}`, each transformer returning null for targets it does not
  own. Do not move resolution into a middleware, and do not add a file middleware: files go through the same routes.
- **Sites are the URLs' roots** (`SiteRoots.cs`, `StartPages.cs`; `SiteRootsTests`, `StartPageTests`). The engine's
  `DefaultUrlManager` asks `IUrlRoots` (its `Roots`, set in code, never a setting; `FixedUrlRoots` for a store with
  no sites): a root's address is in no URL, a host's paths are read below its root (Guid.Empty: below any), absolute
  URLs get the root's host, and with roots a node below none has no URL. `SiteUrls.Manager()` is the site's manager
  over `RTree` with `SiteRoots`: every `ISite` a root, a host's site the one it is an `IDomain` of, else the only site,
  else `IInstallation.DefaultSite`, absolute URLs on the primary domain. It answers from a snapshot (the manager runs
  inside the store and never reads it), made again by `SiteRootsPlugin` after a write of a site, domain, the
  installation or the domain relations (its `OnAfter` runs after commit, outside the lock), and when the store opens
  (`SiteRootsInitializer`, which `AddRendering()` registers, so `AddRelatudeWeb()` too; `SiteRoots.Track(db)` for a store opened by hand).
  "/" (whatever its query) is `RelatudeRequestOptions.StartPage`, by default `StartPages.Default` over the same
  snapshot: a secondary domain 302s to the primary one (never on a local host, `StartPages.IsLocal`), then the site's
  `StartPage` or the site itself; no site, or no way to choose one, is a 500 with the reason, which the content
  endpoint answers. `IDomain`, `IInstallation`, `RSitePrimaryDomain` (one to one) and `RSiteSecondaryDomains` (one to
  many) were made in Web: their ids are their own names' (`ModelIdTests`).
- **Development pages** (`Rendering/DevelopmentPages.cs`; `DevelopmentPageTests` in the CMS repository): in
  Development, for GET and HEAD, the content endpoint claims a page the store has that nothing renders (404, its type
  and the `RenderRazorView` line to add; elsewhere no endpoint claims it and it falls through) and answers "/" with no
  site as a page (500; elsewhere the reason as text). Each links to `IContentEditorLinks` (a seam, the CMS's interface).
- **Packing.** No package of its own (`IsPackable` false): `Nuget\Relatude.DB.Server.nuspec` in the CMS repository
  takes its dll and XML docs from `bin\Release` with the engine's. It references `Relatude.DB.NodeServer` by project.
- **Tests** are in the CMS repository (`Relatude.DB.Web.Tests`), beside the CMS's own and the upgrade test, which sets a
  site up as the `csharp_web_mvc` scaffold does and then runs the CMS on the same database.
- **Scaffolds.** `relatude new --projecttype csharp_web_mvc` (`src/Relatude.DB.Console/Templates/csharp_web_mvc`) is a
  site of pages on Web; `csharp_web_react_ts` serves files and its API through Web. `examples/WebApp.Mvc` and
  `examples/WebApp.Empty` are the templates generated, referencing `src/Relatude.DB.Web` and `src/Relatude.DB.Agents` by project: keep them in step.
- **Docs.** `src/Relatude.DB.Web/README.md` and its skill (`.claude/skills/relatude-web/SKILL.md`, the README under
  front matter) say the same; edit one, edit the other. The manual's Part VII, Websites (chapters 37–49), is the full
  guide. Manuals describe the current state only.
- **Objects in a text** (`Web/Objects/`; `DynamicObjectTests` in the CMS repository's `Relatude.DB.Web.Tests`; 27 Dec 2026): `<relatude-object
  kind settings uses>` in stored HTML is written out as the page is, by an `IDynamicObject` (`DynamicObject<TSettings>`, `AddDynamicObject<T>()`). Facts
  that shape the code:
  - **Found in what is answered, not where it is written**, so a view that says `Html.Raw(Body)` needs nothing: `DynamicObjectMiddleware` wraps GET
    responses in `ObjectStream`, which scans the bytes for the element (not in scripts or comments), holding only what may be the start of one. No
    object added, no page looked through (`DynamicObjectOptions.Any`). A page with a Content-Length is held whole.
  - **`DynamicObjects`** (scoped) is the way without a page: `RenderAsync(html)`, `RenderObjectAsync`, `Write`, `WithUses` (the `uses` attribute, links to
    the nodes the settings name, which is what the link index and a deletion's warning go by).
  - One that fails, takes longer than `Timeout` or is of a kind nobody added writes nothing to a visitor and a box saying why in a preview and in
    Development.
  - `IObjectViews` are asked in turn for the site's own view: Razor's here, the CMS adds the design library's templates.
- **Redirects** (`Web/Models/IRedirect.cs`, `Web/Redirects/`: `RedirectKeys.cs`, `Redirects.cs`, `RedirectPlugins.cs`;
  `RedirectTests` in the CMS repository's `Relatude.DB.Web.Tests`; 18 Dec 2026). Nothing in the engine was changed for
  them. Facts that shape the code:
  - **A redirect is a node**, `IRedirect : IItem` (pinned `a6c916a5-…`, `HiddenInCms`, no revisions, cultures, history
    or text index; `AddWebModel()` adds it): `Name` the address as written, `Key` what it is looked up by (kept by
    `RedirectKeyPlugin` at every write: `scope|path[?query]`, the scope a site's id, `@host` or `*`; `~` for every
    pattern), `Match`, `Site`, `ToNode`/`ToCulture`/`ToUrl`, `Status`, `IncludeBelow`, `KeepQuery`, `Forced`,
    `Disabled`, `Origin` (Manual, Auto, Import), `Batch`, `Priority`, `Note`. `RedirectKeys.Path`/`Query` say how
    addresses compare (lower case, unescaped, no last slash, query sorted, tracking parameters out).
  - **Lookup** (`Redirects.Of(db)`, one per datamodel, made by `Redirects.Track` before the store opens, which
    `RedirectsInitializer` does for a server's stores): `At(key)` is a result cache, then a Bloom filter of every key
    (16 bits a key, made at the first lookup, on a task past 20,000 redirects, with lookups going to the index
    meanwhile), then a query on the indexed `Key`. Patterns and forced redirects are a `RuleSet` in memory. A write of a
    redirect bumps a generation, clears the cache and rules and adds its key to the filter (`Changed`, from the key
    plugin's `OnAfter`).
  - **Resolve** follows redirects on the server to where they end (`MaxHops` 8): scopes host, site, every site; the
    exact key with the query, then without; then a redirect of an address above with `IncludeBelow`; then patterns;
    then `IRedirectSource`s (services, asked last; a source answers its address whole, so the request's query is not
    appended). It ends at a page (`pageAt`, the URL manager's parse as the master admin, a binned page not counted),
    another site's address, an address the store knows nothing of (taken on trust, but not one made by going below
    another), 410, or nowhere (`Loop`, `Problem`). `Try(draft, request)` is one redirect alone, saved or not.
  - **The request** (`RelatudeRequest.Redirect`): GET and HEAD, not in a preview; forced redirects are asked before
    the page is looked for, only when any is forced; every other only when the URL is no page's and no start page.
    Both route transformers return null for a request that will be redirected, and the content endpoint's matcher
    policy claims it and answers. `RedirectAsked` is what was found, for whoever records requests.
  - **Capture** (`RedirectCapturePlugin`, an `INodeTransactionPlugin` on stores with `IPage`): relevant for writes of
    page nodes, of the address, auto-address and name properties, revision actions and `RTree` relation writes; it
    reads the page's published URLs per culture in `OnBefore` (before the store's lock) and again in `OnAfter` (after
    commit), then `Moved` (an Auto redirect from the old URL to the node, `IncludeBelow`, unless one is at the key),
    `Taken` (Auto redirects at an address a page now has are deleted) and, for a deleted node, `Gone`. `Options.Capture`
    and `CaptureWhen(store)` turn it off; `Redirects.Writing` keeps its own writes from capturing. Its `OnAfter`
    swallows every exception. A move made as two transactions (the relation removed, then added) leaves no redirect.
  - **Auto addresses step past redirects** (`RedirectOptions.AutoAddressesAvoid`, on; 19 Dec 2026). Nothing in the
    engine knows of redirects, and the URL manager's uniqueness check is not told whether an address is auto, so it is
    done around the write: the capture plugin's `OnAfter` calls `Redirects.StepPast(node)` first (before `Taken`, which
    would delete the site's own redirect at the address), and its `OnBefore` calls it for a revision action, so a draft
    published steps past a redirect made at its address since. The plugin is relevant while either capture or this is
    on. `AvoidFor` reads the version each language's URL is made of (`RevisionUtil.UrlRevision` over `GetRevisions`,
    which gives a node without revisions as one revision of id Guid.Empty), takes those with the AutoAddress mark whose
    URL (`aboveOf` + address, read with `Unpublished().CultureFallbacks()`) has a redirect by the address itself
    (`HeldAt`: host, site and every-site keys; not patterns, addresses above, disabled ones or one to the node itself),
    and `freeFrom` tries `-2`, `-3`… (200 at most) for one neither a redirect nor a page has, the store's own number
    left off first. The write is a `NodePropertyAction` of the address naming the revision (`RevisionIds`), so it goes
    into the draft whatever the context reads, with the mark left on. The engine's `followName` leaves an address alone
    while the name's slug is unchanged, so the number stays. A live page without revisions whose address follows its
    name is at the redirect's address for the moment between the two writes. `HeldFor(node, address, free)` and
    `AvoidedBy(node)` are what an editing interface asks. Addresses given by `SetAddresses` to copies are stepped too,
    a node at a time.
  - Measured in memory, Release: a million redirects inserted in 10.6 s; a hit 54 µs, a miss 3.4 µs.
- **Search engines and AI, Meta** (`Web/Meta/`, `Web/Models/ISiteMeta.cs`, `Web/Html/HtmlMarkdown.cs`; `SiteMetaTests` in
  the CMS repository's `Relatude.DB.Web.Tests`; 19 Dec 2026, from `plans/meta.md` there; the manual's chapter 48).
  Facts that shape the code:
  - **Settings** are one `ISiteMeta` node per site (pinned to its own name's id; `HiddenInCms`, no page, cultures or
    versions; found by its `Site` Guid, not a relation), made by `SiteMeta.Ensure(site)`. `SiteMeta` (one per
    datamodel, `SiteMeta.Track(db, options)`, which `SiteMetaInitializer` and so `AddRendering()` call; tracking it
    tracks `Sitemaps` too) keeps every site's node as a snapshot, read again by `SiteMetaPlugin` after a write of a
    settings node, a site, a domain or the installation; a request reads no node for Meta. `IsOn(settings, part)` is
    the code's `SiteMetaOptions` (`ConfigureSiteMeta`), the site's `Enabled` and the part's own switch; with
    `Enabled` false in code nothing is tracked or put in the pipeline. The code fields (`HeadHtml`, `BodyStartHtml`,
    `BodyEndHtml`, `SecurityTxt`, `RobotsExtra`) have the administrators' `WriteAccess`. `IPage` has `SharingImage` and
    `HideFromSearch`, which older nodes hold no value of: nothing queries on `HideFromSearch` (an index has no entry
    for a value never written, so the query found no page on Website2); it is read as pages are.
    A file stored in a settings node (an icon, a sharing image) runs no transaction plugin, nor does a revert or a
    log put in place, so the snapshot is also read again when it is older than `SiteMeta.ReadAgainAfter` (15 s, off
    the request's thread), and `ReadAgain()` reads it at once; either takes it, and moves `Version`, only when a
    print of every setting and file differs. `Refresh()` always does. `Ensure` makes a site's node under the
    refresh lock, after reading again: two requests at once made two nodes for one site before (a scratch database
    holds such a pair), and of two the one of lowest id is the site's, whatever is written since.
  - **Indexed** (`SiteIndexing.Of(http)`, once a request): Production, `AllowIndexing`, no preview, the request's
    host a site's (with sites and no default, none is) and its primary domain when it has one. `Indexable` in the
    options has the last word.
  - **Addresses** (`SiteMetaFiles.PartOf`, a fixed set of paths, no store read) are claimed by the content endpoint's
    matcher policy only once the URL is no page, file, redirect or denied page, and answered by
    `SiteMetaFiles.AnswerAsync` before its 404. Texts are answered with an ETag and 304.
  - **The sitemap** (`Sitemaps`): a file per 10,000 internal ids (`FileSize`), kept in the database's storage with a
    manifest per site (`web/sitemap/{site}/`), files holding paths that the request's origin is put before as they
    are served. Writes are marked through a queue (`_marked`, `_branches`) that the loop takes, so a writer never
    waits for the sitemap's lock; `OnBefore` reads a page's address so `OnAfter` can tell a change that moves the
    pages below it. A file never made is made when asked for, stale ones one a round (`LoopEvery`, `RewriteAfter`),
    and `SweepEvery` compares a fingerprint of each file's ids as the anonymous visitor reads them. Nothing runs until
    the sitemap is first asked for (`Started`). Measured on a copy of Website2's 390,000 nodes: the sweep 0.45 s, a
    file of 10,000 pages made in 0.75 to 0.9 s, served in 7 to 35 ms.
  - **Head** (`PageHead.For`, `PageHead.Of(http)`, `Html(present)`, `Present(head)`; `PageHead.TitleOf` is the title
    rule, which the CMS interface mirrors): `SiteMetaMiddleware` (first in
    the pipeline by `SiteMetaStartupFilter`, from `AddRelatudeWeb()`) sets `X-Robots-Tag` for a site not indexed and
    `Vary: Accept` on rendered pages, answers a page's own address asked for as `text/markdown`, and wraps GET bodies
    in `MetaHeadStream`, which decides at the first write: a 200 of uncompressed UTF-8 HTML, rendered by the content
    resolver (`ContentResolver.RenderAsked`, which resolves nothing) for the head tags, or any such page of a site with
    body HTML of its own. It holds a page only up to `</head` (64 KB), or whole when body HTML is set.
    `<relatude-head />` (`RelatudeHeadTagHelper`, `RelatudeHead.For`) places the tags and marks them placed, so the
    stream adds none; the CMS's Scriban has `meta.head`.
  - **Markdown** (`SiteMarkdown`, `HtmlMarkdown.Of`, `IPageMarkdown`), **llms.txt** (made again at most a minute after
    a page write), **icons** (`SiteIcons`: conversions of the icon, or of `IconPng` for an SVG) and **IndexNow**
    (`IndexNow`, a random key kept in the database's storage, posts gathered and sent at most every five minutes, only
    with a primary domain) are read as the anonymous visitor. A page with no name is listed by its meta title
    (`SiteMarkdown.NameOf`).
- **The video player** (`Web/VideoPlayer.cs`, `Web/VideoScript.cs`, `Web/Video/video.js` embedded as `video/video.js`;
  `VideoPlayerTests` in the CMS repository's `Relatude.DB.Web.Tests`). A page holds `<relatude-video src="file URL" …>`
  with a plain `<video controls preload="none">` inside (`FileValue.GetVideoPlayerHtml(db, VideoPlayerOptions)`,
  `RelatudeRequest.GetVideoPlayerHtml`, which marks the field as `GetDynamicImageHtml` does, or HTML an editor stored),
  so nothing runs on the server as the page is made. `video.js` (plain JavaScript, no build or dependencies, a custom
  element in an open shadow root; its pure parts on `customElements.get('relatude-video').core`) makes the player in the
  browser and leaves the plain video when its data cannot be read. `MapRelatudeWeb()` maps, under
  `VideoPlayerSettings.Path` (`/relatude.web`): `GET video.js` (immutable at `?v={VideoPlayer.ScriptHash}`),
  `GET video?src=` (JSON, no-store: name, title, duration, size, poster, original, `qualities`, `subtitles`, `languages`)
  and `POST video/subtitles?src=&language=` (and `video/voice`, see Voice-overs). `src` is parsed by the store's URL manager and read as the visitor (else as
  the `IRequestFileReader` user, the CMS's preview), a stored video with no adjustment, else 404. Qualities are
  `FileAdjustmentVideo` MP4s below the video's shorter side (`VideoPlayerSettings.Qualities`), queued by the data request,
  offered once made, as is the poster (its URL would answer the waiting picture before); the size is ffprobe's display size when FFmpeg is ready and the file is on disk, else the stored one.
  Subtitles only once the spoken transcript is made (its Vtt asked for and waited for up to 3 s, at no cost); languages
  only with a translation provider: the request's site's cultures (else the database's) and `ISite.SubtitleLanguages`,
  as predefined two-letter codes. The POST is the one place a visitor's choice spends translation credits: it starts the
  translated Vtt (`FileAdjustmentTranscript.TranslateTo`) once per video and language. `VideoScriptMiddleware`
  (`AddRelatudeWeb()`'s `VideoScriptStartupFilter`, off with `ConfigureVideoPlayer(o => o.AddScript = false)`, then
  `VideoPlayer.ScriptTag()`) wraps GET responses that are uncompressed UTF-8 HTML in `VideoScriptStream`: bytes written
  through as they come, scanned for `<relatude-video`, holding only what follows the last `</body` seen (matched
  literally, not parsed), so a page without a player leaves byte for byte as it came and costs a scan; one with a
  Content-Length is held whole (16 MB at most) and its length set again.
- **The player's scrubbing** (14 Dec 2026). The data's `frames { quick, all }` are two series of the video's frames,
  each one animated WebP (`VideoPlayer.ScrubSeries`: `FileAdjustmentImage.Frames`, 384 on the longer side, quality 70;
  `all` is `VideoPlayerSettings.ScrubFrames`, 120, and `quick` ten keyframes, the adjustments Relatude.CMS's video
  editor asks for, so a video's are made once for both), queued by the data request and offered once made, null before.
  `video.js` fetches one at the first pointer over the player or the first play (`_loadFrames`: `all`, else `quick`
  and the data asked again at most every 5 s, 24 times, until `all` is made), takes the RIFF container apart
  (`core.readFrames`: each `ANMF`'s picture a still WebP of its own at the sum of the durations before it; the series'
  frames are whole pictures) into object URLs, and `core.frameAt` picks the last begun at a time. Pointed at, the
  scrubber's `.tip` shows the frame and the time; dragged, `.still` (an `<img>` over the video) shows it at once while
  the video is sought one seek at a time (`fastSeek` where there is one), then exactly at the drag's end, the still
  going at that `seeked` or after 1.5 s; `_tick` shows the time dragged to meanwhile. Tests: `VideoPlayerTests` and the
  CMS interface's `test/videoPlayer.test.ts`, which runs the script from its file.
- **ISite's editing hints.** `HtmlEditorStylesheet` (a design file's path for an HTML editor) and `SubtitleLanguages`
  (codes the player offers besides the site's languages); Web only keeps the first.
- **Engine pieces they use.** `StringPropertyModel.EditorStylesheet` (`[StringProperty(EditorStylesheet = "…")]`, a path from
  the top of a CMS's design library, presentation like `TextLines`: out of the state checksum, overridable, the datamodel
  editor's *Editor style sheet*, written by `ModelGen`). `FileAdjustmentTranscript.TranslateTo` (two or three letters;
  bytes version 2, `|to` in the key and URL name `tto` only when set, so every other transcript keeps its key and URL):
  made by `TranscriptConverter` from the spoken Json only when that is made already, never calling the file-to-text
  provider (else it fails), through the translation provider `NodeStore` hands the store (`IDataStore.UseTranscriptTranslation`),
  cue by cue within the provider's limits (`TranscriptTranslation`), times kept; the same language as spoken is the
  spoken transcript. The store marks a translated transcript with the spoken one it is made of
  (`TranslatedFrom`, the ticks of `TextExtraction.CompletedUtc` as hex, set in `resolveAdaptiveFormat`; `@mark` in the key,
  bytes version 3, and in `getFileVersionId`), so a transcript made again has its translations made again at new URLs. A converter's failure without output is kept with its own message (`FileConversionEngine.doConvertWork`),
  where throwing kept "Conversion failed".

## Relatude.DB.Agents (`src/Relatude.DB.Agents/`)

Tools for AI agents (1 Jan 2027): an MCP server for an application while it is developed, and the base Relatude.CMS's own
agent tools and MCP server are built on. MIT, shipped inside `Relatude.DB.Server` as Web is (tests: `AppToolsTests` in the CMS
repository's `Relatude.DB.Tests`; the CMS's side in `Relatude.MCP.Tests`). Facts that shape the code:

- **The shared part** is `ToolSet` (an operation domain as tools), `ToolCaller`, `ToolJson`, `LogReader` and `Mcp/` (`McpToolServer`, which
  a host derives from, and `McpToolEndpoint`). It knows nothing of the CMS. Each endpoint has only its own tools, as the SDK's options are made
  for each request (stateless), so both may be in one application. A handler refuses with `OperationRefusedException` (NodeServer).
- **The application's tools** are operations of the domain `app`, in `App/`. `AddRelatudeAgents()` does nothing outside Development, and there
  is deliberately no option for that, nor a key: the caller is the database's administrator. A request must be from this computer, name a loopback
  host, and pass `Authentication.Describe(http).ViaLocalhost`.
- **Before the application's pipeline** (`AppMcpStartupFilter`), so it needs no second call, and answers while the database opens and when it did not.
- **No tool changes the model**, as an application's model is its C# code.
- **`node_write`** is one transaction. Links, and references to a node made further down, are written after every insert (`NodeWriter._after`), addresses
  last. It is flushed to disk at once, as an agent stops the application by killing it, and what was written in the last second or two was gone.
- **A page written with no address** gets one that follows its name, and `urls` in the answer says where a page that was moved came to. Without an address its URL is an `/assets/…` one, and the first agent tried spent more time on that than on its feature.
- **Answers are kept short**: an empty file or id is null (`ValueJson`), a library's types are named and not described (`ModelView.IsLibrary`), and a
  result past `MaxResultChars` is refused with how to ask for less.
- **The guides** are the skills `relatude-db` and `relatude-web`, embedded as the project is built.
- `ModelDescription` (Relatude.DB.Model) is the one wording of a type, property and relation, for the tools and for `relatude schema`; `PropertyJson`
  (NodeServer) the one reading of a property's value from JSON, for the tools and the admin UI.
- The version of `ModelContextProtocol.AspNetCore` is in three places that must agree: this project, `Bundled.props` and
  `Nuget/Relatude.DB.Server.nuspec` in the CMS repository.

## relatude ui and relatude deploy (`src/Relatude.DB.Console/Ui/`, `Commands/UiCommand.cs`, `Commands/DeployCommand.cs`)

The tool as a page in the browser; for now it publishes a project to Relatude hosting. Facts that shape the code:

- **The page** is plain HTML, CSS and JavaScript in `Ui/page/`, embedded as `ui/<file>`, no build of its own and
  nothing loaded from outside. It talks to `UiServer`'s `/api/*` alone.
- **The local server** (`UiServer`, Kestrel on 127.0.0.1 only, any free port unless `--port`) refuses a request
  whose `Host` is not 127.0.0.1 or localhost at its own port (a name resolving to 127.0.0.1), and an `/api` call
  without the token (`X-Relatude-Token`) or from another `Origin`. The token is in the printed address's fragment,
  which the page moves into sessionStorage.
- **What it remembers** is `ToolConfig`: the personal key per service and the app each project (by its .csproj's
  full path) publishes to, in `{ApplicationData}/Relatude/Tool/tool.json` (`RELATUDE_TOOL_HOME` elsewhere), user
  read and write only on Unix. Never in a project. The page is told a key's last four characters only.
- **A publish** (`PublishJob`) runs `dotnet publish -c Release --no-self-contained` into a temp folder, zips it
  with the files at the root and forward slashes, leaving out `Relatude.Data`, `Relatude.Data.Temp` and
  `relatude.db`, checks the size against the service's `maxUploadMegabytes`, posts it to
  `/api/hosting/apps/{id}/deployments` with the personal key, and follows the deployment's operation
  (`/api/hosting/operations/{id}`) until it succeeds or fails. The page polls the job every 700 ms and changes
  the progress in place. `PublishOptions` is how the command line runs it: `Source` zips the folder's files
  (`ZipSource`: not `bin`, `obj`, `node_modules`, `.git`, the database's folders) with the project's path in it for
  the service to build, `Follow` false ends once the zip is taken, `OnLine` is told each line of the log, and
  `Completion` ends with the job.
- **relatude deploy** (`Commands/DeployCommand.cs`) is the same job with no page and nothing asked, for a pipeline, a
  terminal or an agent. The credential is `RELATUDE_DEPLOY_TOKEN`, else the personal key the page keeps; never an
  option, as a command line is in a process list and a CI log. A deploy token (`rdbd_…`, `HostingClient.IsDeployToken`)
  is for one app and has routes of its own on the service (`GET|POST /api/hosting/deploy`,
  `GET /api/hosting/deploy/operations/{id}`), so the app is the one the service names; a personal key needs `--app`,
  `RELATUDE_APP` or the app the page last published the project to. `HostingClient.UploadAsync` answers a
  `TakenDeployment` whichever it was sent with. Progress is `Output.Info` (stderr), the result stdout, the exit code
  1 unless the deployment succeeded.
- **relatude skills** (`Commands/SkillsCommand.cs`) copies the AI agent skills of the packages a project references
  into the project. It reads the restored project's `obj/project.assets.json` (`libraries` of type `package`, under
  each of `packageFolders`) and takes each package's `skill` folder: `skill/SKILL.md` is the package's own skill,
  named by its front matter's `name`, and `skill/<name>/SKILL.md` one more (`Relatude.DB.Server` carries
  `relatude-db` and `relatude-web`, by the nuspec in the CMS repository; `Relatude.DB.CMS` its own, `relatude-mcp`,
  `relatude-scriban` and `relatude-scripting`). A name becomes a folder, so only lower-case letters, digits and
  hyphens are taken. It writes to `.claude/skills` and `.agents/skills`, whichever exist, else by `CLAUDE.md` and
  `AGENTS.md`, else both; `--check` writes nothing and exits 1 when one is missing or differs; `--references` adds
  the files beside a skill. A project that references projects, as the sites of these repositories do, has none.
- **Hosting's API** is the license server's (Relatude.DB.Services, `Hosting/HostingUserEndpoints.cs`); its answers
  are handed on to the page as JSON. Both commands were tested against a stand-in of that API; the service's own
  side of the deploy routes is tested in its repository (`HostingUserTests`). `relatude deploy` with a deploy token
  deployed a site to the real service from GitHub Actions on 9 Dec 2026; `--source` and the page have run against
  the stand-in alone.

## The visual pivot's drawing (`src/Relatude.DB.UI/src/visual/picture.ts`)

`CardPicture` draws the nodes of a query as blocks in groups, flat or in 3D (26 Dec 2026, taken out of `VisualPivotView.tsx`, as Relatude.CMS's
content lists draw theirs with it too, by an alias to this repository). Facts that shape the code:

- **No React and nothing of the admin UI in it.** It is given a stage, a source of pictures (`CardSource`), a theme and callbacks, and
  told what to draw by `show(content)`. What a block opens, the panels and the settings are the view's. `cardField.ts`, `cardField3d.ts`,
  `layouts.ts` and `cardImages.ts` are its own; keep imports from the rest of the admin UI out of all of them.
- **Flat to 3D is one movement** up to 250,000 blocks, the flat picture taking over once the camera is straight above.
- **Its two users are both looked at after a change**: the admin UI's visual pivot, and *Chart* in a content list of the CMS.
- **The pictures on the blocks** (`cardMedia.ts`; 28 Dec 2026, as they stopped loading until the camera moved again; `test/cardMedia.test.ts`
  in Relatude.CMS.UI). In 3D the loader asks the renderer what the camera sees (`FieldSurface.sight`): the block ids drawn small off screen
  and read back without waiting. Never work it out from the layout there: blocks hide one another and each has a width of its own, which is
  also what the shader shows a picture by (`vDetail`), not the zoom at the point in focus. A look follows every change of view.
- **Nothing may wait for the next movement.** Whatever is still to come keeps `kick` going; what is put off has an end of 4 s; a request
  for a view that was left is stopped, and at most four are on their way, as a browser has six connections. A sharp level has few layers:
  who gets one is settled by `assign`, and the rest get the level below.
- **How wide a block is before it shows its picture** is the user's (`setPictureWidth`, 5 to 200 css px on a log scale, 25 usual), by a slider in both views that
  is there only where it does something: pictures on, and `alwaysPicturesBelow` (5,000) blocks or more, as fewer show them at any size. A low
  limit is tens of thousands of pictures on a screen, so the small ones share texture layers (`levelTextures.ts`, both renderers' storage), a
  level grows as it is needed, and the 16 px ones are the server's 64 px shrunk in the browser. What `cardMedia.ts` does a frame or a pass is
  done for all of those: flat arrays by card, no map, set or text key.
- **What the engine was given for it**: `Buckets()` cuts dates by calendar step and numbers at given places with the pivot's own code
  (`GroupBuckets.cs`), `IdTerminals` answers changed and created times, `WherePublishedIn("*", …)` and its `orNone`.
- **A min or max of an index** is found again when the last node with the lowest or highest value goes (`ValueIndex`); it was kept before,
  so a range facet could start at a value no node had. Tests: `IdTerminalTests`, `PublishedInTests` in the CMS repository.

## The datamodel's diagram (`src/Relatude.DB.UI/src/components/diagram/`)

Boxes and lines drawn with WebGL (1 Jan 2027, as the SVG it was took 25 to 110 ms a frame at 400 types; now 1 to 7). The *Graph* tab is another drawing,
still SVG. Facts that shape the code:

- **`picture.ts` has no React**: camera, pointer, movement and drawing. The component keeps what is remembered and calls `show(content)`; a frame of a
  drag or a zoom never renders React. Positions and lines reach the component as the hand lets go.
- **Arranging and routing are a worker's** (`arrange.ts`, `arranger.ts`), as they take seconds at some hundred types. An answer holds only the lines that
  changed, so none may be passed over except by a new arrangement, which answers them all. `layouts/methods.ts` is without icons for the worker.
- **While the lines are found** a dragged box's stretch after it (`followBoxes`), and after a new arrangement they go straight. A box cannot be moved then.
- **Text is the browser's**: a box is painted on a 2D canvas at the size it is shown in and is then a texture (`sprites.ts`), painted again once a zoom
  rests, some milliseconds' worth a frame. A picture at its own size goes on whole pixels, or it blurs.
- **`look.ts` says what a box and a line look like**, once, for the screen and for the SVG file (`svg.ts`). A new mark goes there.
- `indexedIn` in `overrides.ts` is for many properties at once; `isIndexed` looks through every type for each.

## Finding a node in the admin UI (`src/Relatude.DB.UI/src/components/NodeFinder.tsx`, `server/nodeNames.ts`)

One way to choose a node for a setting that holds it by id (31 Dec 2026; step 1 of `plans/relation-rules.md` in the CMS
repository; tests: `UIQueryLookupTests` in its `Relatude.DB.Tests`). Facts that shape the code:

- **`UserGroupField`** is every access field, in the datamodel editor and a node's Meta tab, and **`NodeField`** any other node (the Meta tab's
  collection). Both open `NodeFinderDialog`. A new setting that holds an id of content uses one of them, never a box for a Guid.
- **`query.lookup` finds by id, name and text**, names first. The text index holds no users, groups, sites or languages, and is not there at all in many
  databases, so a lookup by it alone finds no group. Up to 1,000 nodes of a type the names are read, in any case; past that the index of names
  answers, which compares letters as they are.
- **A type only a draft has** answers nothing. It answered every node before.
- **Names are asked for as they are drawn** (`nodeOfId`, gathered into one `query.refs`) and only while the database is open. `EditorContext.open` goes by
  the database's live state, not by the page as it was read.
- A database's own group with a built-in one's name is told apart by `ownName`, as many have "Members".
- A new command the forms send as they open needs an answer in the CMS introduction's practice database too (`tour/practice/db/server.ts`).

## Queries over many nodes (`DataStores/Sets/`, `Indexes/KvStore/ValueColumn.cs`, `Relatude.DB.TextIndex/`)

What keeps facets, pages in order and text searches at a few milliseconds over a million nodes (28 Dec 2026; the
median of SpokeWorks' queries with results over 100,000 went from 186 to 6 ms, uncached, with the same answers). Tests
in the CMS repository's `Relatude.DB.Tests`: `SortKeysAndSetsTests`, `LargeResultTests`, `TextIndexManyDocumentsTests`.
Facts that shape the code:

- **Never a tree probe per id.** `NativeKvValueIndex` holds an index's values as a `ValueColumn<T>` once a query reads
  enough of them (`ColumnFor(idCount)`, null when it does not pay): two bytes an id for up to 65,535 different values
  (numbered, so a pass counts numbers and looks at each value once), else the values themselves; none for text of more.
  Written through under the store's write lock, dropped at a rollback, a reset and when it cannot hold a value. Its bytes
  come out of the page cache (`TryReserveForColumns`, a third of the budget at most), so the engine keeps to its budget.
  `HasFastPointLookup` is true while there is one: ask `ColumnFor` first where a loop is to come.
- **A property few nodes have is counted from a compact column** (`CompactNumbers`: a bit a node, and two bytes only for
  those that have a value; 29 Dec 2026), as a shop has fifty of them. A set of ids for each value was slower, as testing a
  few nodes on hundreds of large sets misses the processor's cache, and an ordinary column for each took 120 MB more for a
  million nodes. Of a property most nodes have, the set of each value does as well as the column.
- **A count is kept under the bounds or value as they are**, never under `GetCacheKey`, which reads the index's tree
  several times for a bound no node has: that took longer than the counting.
- **An `OrderBy` is not made until something needs it.** `NodeCollectionData` keeps the orders asked for (`_orders`) and
  `Page` and `Take` pick their rows by `SortKeys.First`, a number an id. Every other use goes through `_ids`, which makes
  them. Equal values stay in the order of the set, as a stable sort leaves them; an id with no value is last.
- **An `IdSet` has an order and a lookup form.** `Bits` is a set that enumerates ascending; `LookupBits` is the bits of
  any set, for counting and testing alone. A list keeps its order (a relation's is the editor's), and an intersection
  has the order of the smaller set, so do not make bits of a result that had an order. An ascending list becomes bits.
- **All uncachable sets have the same `StateId`**, `long.MaxValue`. Nothing may be remembered by a state id, nor two sets
  taken for the same by it, without a test for that one (`SetCacheKey.NotCachable`, `Definition.GetFacetPropertiesForSet`,
  `EvaluateFacetsAndFilter`), or one result gets another's facets. It shows with `SetCacheSizeGb` 0, so test with that too.
- **Text search matches first and scores after.** The words' documents are combined as bits, and only documents in the
  result and the query's base set are scored (`SearchForRankedHitData(…, within, …)`). `SimilarTerms` finds near words by
  passing over every term that begins with letters already too far off. It reads the blocks as they are stored, not through
  the cache, and what it found is kept, as a search with no match is asked again with the same words.
- **Values of very many nodes without reading them** (`DataStoreLocal.ManyNodes.cs`, `ManyNodesTests`): `IDataStore.GetSingleVersions` answers the
  type and meta of each node that has one version, and none for the others; `GetIndexedValues` a property's indexed values of many
  ids at once, each different value once. For an administrator's context alone, as they test no read access: whoever
  asks filters first. Default methods answer null, as a remote store does: read the nodes then. An index holds what
  readers read, so a value from it is right only for a node with one published version. The CMS's gridviews are made of them.
- **Measure in Release**, as a Debug build works out every cached set again to check it (`SetRegister.createOrLookup`), and
  with `DOTNET_TieredCompilation=0` when a run is some seconds: code not yet optimized once hid which of two versions was
  the quicker.

## A text search that passes types by (`TextSearchReach`, Relatude.DB.Model)

A search of a type with no text index answers nothing and throws nothing, so an agent and its developer took a working search for a broken one
(1 Jan 2027, as the owner asked; tests: `TextSearchReachTests`, `UIQueryLookupTests`, `AppToolsTests` in the CMS repository's `Relatude.DB.Tests`).
Facts that shape the code:

- **A new database indexes text by default**, set in `SettingsLocal.CreateWithNativeEngines` and in the start wizard's `StartKit`. The default of the
  setting itself stays off: turning it on changes the state checksum, so an existing database would read its log from the beginning.
- **Nodes stored before their type was text indexed are indexed from the next open** (`indexTypesNowTextIndexed`, `DataStoreLocal.TextIndexing.cs`), as a
  search would otherwise stay empty and now with no reason given. The index record keeps which types were (`TextIndexedTypes`). In a record from before
  that, a type whose 20 oldest nodes have no text is taken as new. The model editor queues a type it turns on as well, so those are done twice.
- **A site is an `ISystemCollection`**, which says `TextIndex = False`, so a home page has to say True itself: the templates and starters do. Saying
  it on `ISite` would rebuild every site there is.
- **`NodeTypeModel.TextIndexOrigin`** keeps who said it, as the store then fills `TextIndex` in for every type. A type that says False itself was meant to
  be left out, and is named only where nothing searched is indexed.
- **Who says it**: the store's log, once a type (`WarnWhenNeverSearched`, only as a search came back empty), the agents' `query` and `model_describe`, and the
  admin UI (`notSearched`, `NotSearchedNote.tsx`). Never an exception, as searches that answer nothing today would start to fail.
- **The admin UI's top search finds names first** (`QuickNodeSearch`, `named`), on every keystroke: read up to 1,000 nodes, looked for within names up to
  20,000, and past that only names that begin with the text. `Contains` on the disk index took 0.1 to 0.5 s a form at 300,000 names, `StartsWith` under 30 ms.

## Opening while another process holds the files

A host that starts the new process before it has stopped the old one (Azure App Service's overlapped recycle) makes
two processes meet at a database's files. Facts that shape the code (tests: `HeldFilesTests`, `ServerHandoverTests`
in the CMS repository's `Relatude.DB.Tests`):

- **The log is locked first and let go of last.** `DataStoreLocal.initialize()` makes the `WALFile` before the state
  store and the index engines, and `Dispose()` disposes those before the log. So a process that has the log finds
  the files opened after it held by no running database. Keep that order.
- **A held index or state file is replaced, not waited for.** `NativeKvFileRecovery.Open` with
  `NativeKvOpenOptions.ReplaceHeldFileAfter` (3 s, `HeldFileWait`) starts the next generation of the file beside it
  (`nativekv.2.db`, `state.2.db`; `FileKeyUtility.IndexEngine_GenerationFileKey`), empty, which the store fills from
  the log; the highest generation is the one in use, and an open deletes the lower ones it can. A database gives its
  engines the options through `NativeKvOpenOptions.Within` (an `AsyncLocal`) around its factories, so an engine made
  by anyone inside `initialize()` gets them; an engine opened by itself waits as before. The text and vector index
  files still wait.
- **Memory mapping.** `Pager` maps its file only for bulk write-outs, and not at all on a network share
  (`NetworkStorage.IsNetworkPath`: UNC, a network drive, App Service's `%HOME%`, cifs/nfs/fuse mounts; unknown counts
  as a share) unless `BPlusTreeEngineOptions.MemoryMap` says. `SettingsLocal.MemoryMapIndexFiles` (Auto, On, Off) is
  the database's say for its index engine and state store; the service caches follow the disk.
- **Asking who holds a file is slow.** `FileLockHolders` goes through every open handle on the machine: 2 s here with
  two million. `FileOpenRetry` asks as a wait begins, and again as it ends only when it took over 15 s.
- **What is said.** `FileOpenRetry.Listen` hands every held file an open meets to a listener (`FileLockEvent`; one
  with `Waiting` when a wait begins); `DataStoreLocal` collects them in its constructor and in `Open` and writes one
  critical log entry (`DataStoreLocal.HeldFiles.cs`), a failed open's once an hour a file. An engine's
  `OpenRecoveryNotice` is logged as critical with the same details. `ProcessJournal` (`logs/process.journal.txt`)
  holds a line per process for opening, open, told to stop, closing and closed, which those entries quote.
- **Handover** (`RelatudeDBServer.Handover.cs`, server setting `HandOverToNewerProcess`, on by default): before a
  container opens, `TakeOverIfHeld` tries the log; held, it writes a `HandoverRequest` beside it
  (`data/handover.request.txt`, `IIOProvider.WriteNote`, which on blob storage goes past the container's lock) and
  waits up to 15 s. The process holding the database polls for one (2 s on disk, 6 s on other storage), writes its
  critical log entry and journal line, then closes the container and keeps it closed. A process refuses for two
  minutes after it took a database over. A request from before a process opened is not for it, and the opener
  deletes the request.
- **Nothing is written to the storage after a store's streams are closed.** On blob storage any append takes the
  container's lease, which is let go of only in `CloseAllOpenStreams`: a line written after it would hold the
  container for as long as the process lives. The journal's last line and the handover's entries are written before
  the close for that reason.

## Older versions of a node (`DataStoreLocal.Versions.cs`)

`FindOlderVersions` answers saves, not writes (31 Dec 2026, as the owner chose; `VersionTests` in the CMS repository's
`Relatude.DB.Tests`). Facts that shape the code:

- **The indexing tasks write a node again after each save**, a second or so later, so its chain in the log is two writes or
  more a save. Writes with the same `contentOf` (everything but `NodeConstants.IsIndexProperty`) are one version, at the time
  of the oldest, and those with the content of the node now are none. A new index property has to be in `IsIndexProperty`.
- **`maxCount` counts versions**, so the walk of the chain (`WALFile.walkChain`) reads on until it has them, and one more.
- **Compare nodes as they are read from the log**, never one from memory with one from the log: reading fills in defaults.
- A test that counts writes of an indexed type by the log itself is a race with the indexing.

## Project and changed here (settings, model changes, logs, endpoints, schedules)

Everything the admin UI edits is the **project's** (`Relatude.Settings/`, committed and deployed) or **changed here**
(`overrides/` in the database's storage), which wins (1 Jan 2027; until then they were called SHARED and THIS SERVER, and
the model's *overrides*; tests: `SettingsOverridesFileTests`, `CustomSettingsTests` in the CMS repository's
`Relatude.DB.Tests`, `dbOrigin.test.ts` in Relatude.CMS.UI). Facts that shape the code:

- **The words** are for people alone: *built in*, *project*, *changed here*, *added here*, *removed here*, *locked by
  appsettings* or *code*, *model change*; *Save to project*, *Download for the project*, *Undo*. *Discard* is for edits that are not saved. File
  names, commands, the C# API and `--overrides` keep the word override. Do not show a user the old words.
- **`origin.ts`** (no JSX) is the one place that says where a value comes from and what its tag offers; `OriginTag` draws it.
  A new page with layered values makes an `Origin` there.
- **An entry of the file may hold more than the field** (`EntryView`, `UISettingsProject.cs`): an object the project lacks and an added
  list element are saved and undone whole, and the texts say so (*all of it*). Never save a field's path alone to the project.
- **What one press leaves here** is `stays`: a secret, or an entry holding one; what configuration decides; and what
  usually differs between installations, `StaysHere` on a `SettingDefinition`, a list or an `ICustomSettingsDefinition`. Mark a new setting that is
  a memory budget, a folder or the like.
- **Development decides what is offered first**: saving to the project there, downloading elsewhere, as a deployed copy is replaced.
- **Comments in the project's file are lost** as it is written again, so a page asks first (`SettingsComments`, `mayRewrite`). The headers
  the server writes itself are none: a changed header text goes beside the old one there.

## Encryption at rest (`LocalSettings.Encryption`)

Built 16 Dec 2026 from `plans/encryption-at-rest.md` in the CMS repository; the manual's §12.3. Facts that shape the
code (tests: `EncryptionAtRestTests` in the CMS repository's `Relatude.DB.Tests`):

- **Settings and keys.** `EncryptionSettings` (`Key`, `OldKeys`, `EncryptLog`, `EncryptBackups`, `EncryptFiles`;
  all off by default, a switch on with no key throws in the store's constructor, `initEncryption`). `StorageKeys`
  (Relatude.DB.IO) is the key ring: a key is 32 bytes in base64 else SHA-256 of the text, and every file's own key is
  HKDF-SHA256(key, salt, label).
- **The log is format 1003**, 1002 with every byte at the same place (`LogCipher`): AES-256-CTR, counter block the
  transaction's timestamp and the 16 byte block of the file, the file id as the key's salt. Plain: markers, timestamp,
  count, writer, flags, each action's length, its first byte and, for a node action, its operation and the 20 byte
  version-chain header (22 bytes). Encrypted: the rest and the 4 byte checksum, which is of the plain bytes, so a wrong
  key shows as a checksum that fails (`LogCipher.Find` tries the keys on the first actions; `LogKeyException`). No
  authentication tag, as decided: it would move every position.
- **Everything reads nodes by position through three places**: `WALFile.ReadNodeSegments` and `walkChain` (the
  20 bytes before a node hold its timestamp), and the history's `LoggedNodes.Read`. `LogReader` and
  `LogTransactions.Read` decrypt each action in a copy. A new reader of the log must do one of these.
- **A timestamp and place are used once per key.** A revert cuts the file in place, so `truncateWalFiles` appends an
  empty transaction stamped with the newest timestamp cut away (`WALFile.AppendTimestampFloor`, encrypted files only):
  the head after a revert of an encrypted log is that timestamp, not the one reverted to.
- **Copies** (`LogCopy`): a copy kept otherwise than its source (encrypted, plain, another key, another file id) is
  converted a transaction at a time, positions unchanged; otherwise bytes are copied. `LogCopyEncryption`
  (Relatude.DB.DataStore: `AsLog`, `AsBackups`, `Encrypted(key?)`, `Plain`) travels through
  `IDataStore.RewriteStore`/`CopyStore` and `RewriteTask.Encryption`; a backup is `AsBackups`, a hot swap always
  as `EncryptLog` says. A log before 1002 cannot be converted (no writer header): it is truncated instead.
- **The job `encrypt-log`** (`ConvertLogEncryption`): the log converted into the next numbered file with the same file
  id, most of it with no lock, the tail and the swap under the write lock, flagged like a rewrite so a crash leaves no
  half file; then the secondary log converted beside itself and put in place. The state and indexes name the log by
  file id and position, so they stay valid.
- **Files** (`FileCipher` in Relatude.DB.IO, `MultiFileStore`): header (magic 8, salt 32, frame size 4), frames of
  64 KB sealed with AES-256-GCM, nonce the frame number and a last-frame flag, tag 16. An encrypted file's name ends
  `.rdbx`, part of the store key, so plain and encrypted files coexist; stored size is
  `FileCipher.StoredSize(length)`, which every size check uses; `TryGetLocalFilePath` answers false for one;
  multipart uploads keep their writer in memory by file id. The job `encrypt-files` is `rewriteFilesAsync` within
  each MultiFile store, whose `needsRewrite` also asks whether a file is kept as the store now writes.
- **Server.** A download's choice is kept by `store.downloadOptions` and named in the GET by `options`
  (`DownloadOptions`), never the key. `backup.restore`, `store.adoptFile`, `store.uploadAdopt` and time travel read
  with the database's keys plus a typed `FileKey` and write as `EncryptLog` says (`logEncryptionOf`);
  `store.logFileReadable` is asked before the database is closed.
- **Not built**: encryption of indexes, caches and the conversion cache; SingleFile stores; a key for hosted apps
  (Relatude.DB.Services); benchmarks with encryption on.

## How words are said (`Pronunciation`, `src/Relatude.DB.DataStore/Voice/`)

A word list for the voice, and tags in a text (26 Dec 2026, as the user asked for phonetics; the manual's §34.5; tests:
`PronunciationTests` in the CMS repository's `Relatude.DB.Tests`, and in Relatude.DB.Services'). Facts that shape the code:

- **The Voice service does the work** (its `Pronunciation.cs`): it finds the words in the text and writes the vendor's
  tags itself, after the text is escaped. A database sends `pronunciations` and `markup` as they are. A service from
  before says so by `SpeechVoices.MaxPronunciations` 0, and refuses a call with either: publish the service first. It has
  words of its own for every customer, written in the license server's backoffice (Voice), said after a call's own.
- **`PronouncingVoiceProvider`** is put round every provider by `NodeStoreServices`, so `Services.Voice` is always one
  and voice-overs go through it (`UseVoiceOver`). It adds the database's words (`Services.VoicePronunciations`, in memory
  alone) to a call, those of the call going before the same word of its own. Only words the text may have are sent, as
  `CachingVoiceProvider` keys by them: a word more has no other text read again. Past the wrappers, `IVoiceProvider.Service`
  is the provider that does the work: use it, not a test for `CachingVoiceProvider`.
- **Kept as text**, a word a line (`Pronunciations.Parse`, `ToText`), on Web's `IInstallation.Pronunciations`;
  `InstallationPronunciations.Apply` gives them to the store at a write of the node and at the open, beside the search words.
- **What is wrong with a spelling** is `Pronunciations.ProblemOf`, for whoever saves one. The service passes a bad one over
  rather than refuse a call, as a site sends its list with every text, and says `X-Ipa: skipped` (`SpeechAudio.IpaSkipped`).
- **A female or a male voice** (`SpeechOptions.Gender`, 26 Dec 2026, as the user asked) is a wish the service answers with
  the voice staff set for the language in the license server's backoffice (Voice, *Languages*), else one of its own choice.
  It is sent only where no `Voice` is named, and a service from before it refuses the call (400): publish the service
  first. `CachingVoiceProvider` keys by the gender, not by the voice it came to, so a sound kept is as it was when staff
  choose another. Voice-overs ask for none.
- **The service has several vendors** (Azure and, since 26 Dec 2026, Gradium), and staff prefer one, set a voice for a
  language and choose the voices offered, in the same backoffice. So the voice of a language may be an HD one at a price of
  its own: `SpeechVoice.Chosen` and `CharsPerCredit`, not `Default` and the two prices of `SpeechVoices`. Only `Hd` is sent
  as a quality; `Standard` leaves the choice to the service.
- **Voice-overs are not made again** for a word more: their key has the language and the transcript's mark alone.

## Voice-overs (`FileAdjustmentVoiceOver`, `src/Relatude.DB.DataStore/Voice/`)

A recording heard in another language: its transcript, translated, read aloud over its own sound (24 Dec 2026; the
manual's §34.5; tests: `FileAnalysisTests.VoiceOver.cs`, `VoiceProviderWireTests`, `VideoPlayerTests`,
`FileAnalysisTests` in the CMS repository). Facts that shape the code:

- **A conversion to MP3 with a converter of its own.** Converters are found by `FormatPair`, and MP4 to MP3 is the
  native video converter's, so the pair carries `VoiceOver` and `IFileConverter.MakesVoiceOvers` says which converter
  makes them. `FileAdjustmentBase.FormatsFrom(format)` gives an adjustment's pair: use it, not `new FormatPair`.
- **`VoiceOverConverter`** checks what is free first (a transcript made, a provider, a voice for the language, not the
  language spoken), then has the translated transcript made through `ConvertAsync`, reads it in parts
  (`VoiceOverSound.PartsOf`: 900 s and 15,000 characters at most, cut at the longest pause) and mixes with ffmpeg.
  `VoiceOverSound.PhrasesOf` joins subtitle lines into sentences and drops what is in brackets.
- **The gain is a sound of its own** (`WriteGain`, 8 kHz): the original is multiplied by it, 0.14 while the original or
  the translation speaks, pauses under 1.5 s talked through. It runs past the length, as `amultiply` ends with the
  shorter. A mono original is made stereo by `pan`, as ffmpeg's own upmix takes 3 dB off it.
- **Keyed by the transcript's mark** (`MadeFrom`, as a translation's `TranslatedFrom`), never started by a URL
  (`notStarted`), and answered with `VoiceOverConverter.Silence` until made. `ClearFailedConversion` forgets a failure,
  and its transcript's, which are otherwise kept an hour.
- **`IVoiceProvider.SpeakTrackAsync`** is the call behind it, `POST /api/voice/track` of the Voice service: one charge
  for every line, as each call costs a credit at least. A provider that has it says so by `SpeechVoices.MaxTrackSeconds`,
  0 from a service from before it. `CachingVoiceProvider` keeps no tracks. The store is handed the provider by
  `UseVoiceOver` (`NodeStore`'s constructor).
- **`TryGetProgressInfo` answers a running converter's live status** now, for every conversion.
- **On a site** (`VideoPlayer`, `VideoVoices.cs`): the player's data gives each language a `voice` (`{ url }`, null where
  there is no voice), and `POST {Path}/video/voice` starts one, the other place a visitor's choice spends credits.
  `VideoVoices` keeps the languages half an hour, asked for behind the visitors, and none where the license lacks the
  `voice` account. `video.js`'s `followVideo` keeps an `<audio>` with the muted video; the CMS's
  `media/voiceTrack.ts` is the same code and one test runs both. A sound says `canplay` after every seek, so only a
  paused one is started there: it once sought itself thousands of times a second. The sound and its volume are
  `_heard()`'s, the video's or the voice's.

## Usage data in the heartbeat (`NodeServer/Usage/UsageMeter.cs`)

`RelatudeDBServerSettings.DoNotShareUsageCounts` (false by default, so counts are shared unless it is set; the admin UI's Account page, *Anonymous usage data*, under Cloud
sign-in, with a dialog listing what is sent) adds a `UsageReport` to the heartbeat and makes it beat every minute
(`LicenseLogin.tickAsync`: a one-minute timer, beating when ten minutes, or one while sharing, have passed). Facts
that shape the code:

- **Not from localhost.** Usage goes with a beat only once the process has served a request that is not
  `LocalRequest.IsLocalhost` (`UsageMeter.ServedElsewhere`, set by the middleware, never set back): a server used from
  its own machine alone beats every ten minutes with no usage, as with sharing off. A request through a proxy counts
  as from elsewhere, as `IsLocalhost` refuses one.
- **Counted always, sent only while on.** `UsageStartupFilter` (added by `AddRelatudeDB()`, first in the pipeline)
  counts every request by method (known methods, else OTHER) and as a page view a GET answered 2xx with `text/html`
  outside the admin UI's path and the paths libraries name (`NotAPageView`). Every beat calls `UsageMeter.Take`,
  shared or not, so a beat never carries counts from before sharing was turned on. CPU is the process's
  processor time since the last take over the wall time and cores; memory the working set and GC heap; nodes,
  redundant log actions (`DataStoreInfo.LogTruncatableActions`) and log file size summed over the open databases;
  admin UI sign-ins counted at the master login and Relatude Services' callback (`UsageMeter.AdminLogin`).
- **Responses** (19 Dec 2026): the same middleware counts every response by status code (100 to 599; an exception out
  of the pipeline as 500 when nothing was sent), exceptions (thrown out, or caught by an exception handler further in,
  told by `IExceptionHandlerFeature`), bytes sent (`CountingResponseBody`, put in place of the response body feature
  for the request and put back: the stream, the pipe writer and `SendFileAsync`; compressed bytes where compression is
  inside) and how long requests took (`RequestTimings`, swapped out whole at each take: count, total, longest, those of a
  second or more, and a histogram of buckets 15% apart from which the median and 95th percentile are read, within 7%;
  WebSockets and `text/event-stream` answers are not timed, as they last while open). `TakeResponses` is the part a
  test calls. Transactions and queries are each database's `CountTransactionsSinceClearCache`/`CountQueriesSinceClearCache`
  less what the last take read (kept by the store in a `ConditionalWeakTable`; a lower count started again), queued tasks
  the pending ones in memory and persisted, and uptime, `RuntimeInformation.FrameworkDescription` and the operating
  system (family, version, architecture, `container`; never the machine's name) readings of now. The admin UI's
  *What is shared* list says it all. Tests: `UsageMeterTests` in the CMS repository's `Relatude.DB.Tests`.
- **Suspect requests** (`SuspectRequests`, 19 Dec 2026): each request is told by its address alone, after it is answered:
  a secret (rules by kind: `env`, `git`, `vcs`, `keys`, `config`, `dump`, `data`, the last the database's own folders),
  injection (traversal, SQL, script, `${jndi:` and the like in the raw request line, decoded twice at most, as the
  server takes dot segments out of the path), or a probe for software no site here runs (WordPress, phpMyAdmin, `.php`
  and the like). Counted by kind in `Suspect`; a secret answered 2xx with a body that is no HTML page is a leak
  (`IsLeak`: a single page app answers every address with its page), counted as `leak` and by kind in `Leaks`, and
  written once an hour a kind to the default database's critical error log and the server's log
  (`RelatudeDBServer.WriteCriticalNote`). Nothing is refused, and no address is kept. Tests: `UsageMeterTests`.
- **Libraries add parts** with `UsageMeter.AddSource(name, take)`: the CMS adds `cms` (its `Api/CmsUsage.cs`).
- **The license server's side** is Relatude.DB.Services' `Licensing/LicensingContracts.cs` (`UsageReport`,
  `CmsUsageReport`): change both together. It keeps each beat as an entry of its license log `license-usage`,
  which the backoffice's Usage page reads. A column added later goes in its `UsageColumnsAddedLater` too, which
  `LicenseLog.AddLaterColumns` adds to a log made before it, as its service logs are otherwise only created when missing.

## Median and histogram in logs (`Logging/Statistics/StatisticsDistribution.cs`)

Two statistics for number columns, `Median` and `Histogram` (31 Dec 2026, as the user asked, about 1% close; the manual's
§32.3; tests: `LogDistributionTests` in the CMS repository's `Relatude.DB.Tests`). Facts that shape the code:

- **One state for both.** They are kept under one key (`Log.getStatisticsFileKey`'s "Distribution"), so a column with both counts
  once and either answers for the other. Adding the one to the other builds nothing and loses nothing.
- **The bucket is the top of the number's own bits** (`ValueBuckets`: the exponent and six bits of the mantissa), a shift and no
  logarithm. Its middle is at most 1/128 off, and keys sort as numbers do. Whole number columns take the middle of the whole
  numbers in a bucket, so they are exact below 128. Changing the buckets needs a new `formatVersion`.
- **Counted in sorted arrays, kept as bytes** once an interval is over (`Condense`): 0.5 MB in place of 2 for a busy column.
  Measured on the slow cores: about 30 ns to count a value, half a microsecond more for a whole entry.
- **`Histogram.Bars`** makes the bars from how many values are below each edge, never by putting whole buckets in bars, or bars
  about as wide as a bucket come out jagged. Growing bars take the standard series of preferred numbers (`_steps`), each step
  about a quarter wider than the last: with 1, 1.2, 1.5, 2… the wider ones looked like peaks.
- **`CustomLogs.Update(…, rebuildStatistics: true)` builds only the statistics that start empty** (`newStatistics`, by key). It built
  all of them again before, from the entries alone, which are kept for a shorter time than the statistics are.
  `LogStore.RebuildStatistics` still starts all of them over.

## Entries a log lets go of (`Logging/Log.cs`)

A log held for long (a page read off storage that does not answer) must not hold up what records into it, so past a backlog of 20,000 an entry waits
a second (`BacklogWait`) and is let go of (2 Jan 2027, as the owner asked: it was counted before, and said nowhere but on the Logs page; tests:
`LogStuckTests`, `LogWarningTests` in the CMS repository's `Relatude.DB.Tests`). Facts that shape the code:

- **`Record` answers false for it**, and true for one in the backlog, which is taken but not on disk. `flushToDisk` waits instead, and so does
  `LogStore.RecordWaiting`, for code that deletes the source afterwards, as a log moved to another file interval does.
- **Said once as it starts and once as it is over** (`DropsOverAfter`, 10 s without one), not for each entry. `warn` goes to `FileOpenRetry.DefaultLog`
  and, on a task of its own, to the log's `Report`: it is said holding the log or by a query, and ends up as an entry in the system log.
- **A message that begins with `WARNING: `** is a warning in the database's messages, and `DataStoreLocal.LogWarned` hands it to the server's log.

## The link index (`DataStoreLocal.Links.cs`, `LinkExtractor`)

Which nodes and addresses each published version links to, for "what links to this" (18 Dec 2026, from
`plans/link-index.md` in the CMS repository; the manual's chapter 23, *What links to a node*). Facts that shape the
code (tests: `LinkIndexTests` in the CMS repository's `Relatude.DB.Tests`):

- **Two internal base properties of every type**, `_linkNodes` (`NodeConstants.SystemLinkNodesPropertyId`, a Guid
  array) and `_linkUrls` (`SystemLinkUrlsPropertyId`, a string array), indexed and culture sensitive as any array
  property, `Internal` so history, the CMS's JSON, GraphQL and the admin UI pass over them. So the index follows the
  log, reverts and rewrites with nothing of its own. Adding them made every database read its log from the
  beginning once at its next open (two new indexes).
- **Made by the text indexing task** (`TextIndexTask`, `GetTextExtract`'s `LinkNodes`/`LinkUrls`), in the same
  system write as the search text, so of published versions alone and a moment behind the log; with instant text
  indexing they are set at commit (`SetLinksAtCommit`). A type with a property that can hold a link and no text
  index queues the task at every write too (`Utils.evalIndexing`'s `linkIndex`). The task writes the values only
  where they changed (`linksToWrite`), an ordinary update carries them over (`ForceTypeValidateValuesAndCopyMissing`),
  and they are index properties wherever those are told apart (`NodeConstants.IsIndexProperty`: no change time, no
  second text task, not a difference between two versions).
- **`LinkExtractor`** (`Version` 1) reads a version: `Reference` and `References` values, and in HTML and Markdown
  properties the `href`, `src`, `poster` and `srcset` attributes, Markdown links, autolinks and definitions, and any
  loose `rdb:` token; inner nodes at any depth (a type bears links when it or an inner type it embeds does). A stored
  link is resolved to its node (`TryParseContentLink`, an int key to its Guid); an address is kept normalized
  (`LinkUrl.Normalize`: scheme and host lower-cased, no fragment, 2000 characters at most; anchors and `data:`,
  `blob:`, `javascript:` addresses none). The node itself is no target of its own.
- **What was indexed how** is in the index record (`IndexRecord.LinkIndex`: the extractor's version and, by type,
  its link-bearing properties). `syncLinkIndex` (at open, and when `SettingsLocal.EnableLinkIndex` changes, which the
  scheduler's round notices) queues the nodes of every type whose properties differ from the record: all of them the
  first time, a type whose property became HTML, and after the index was off. Raise `LinkExtractor.Version` when what
  it reads changes.
- **Reads**: `IDataStore.GetLinksFrom(id, ctx, revisionId?)` (extracted from the version the context reads, or the
  one named, a draft too), `GetLinkSources(nodeId | url, ctx)` (the union over the property's indexes of every
  culture, as a culture's index holds what its readers read, filtered by the context's readable ids),
  `GetLinkedNodeIds`, `GetLinkedUrls(prefix, skip, take)`, `GetLinkIndexStatus`, `ReIndexLinks`, `ClearIndexedLinks`,
  `IsOwnUrl`; default methods that answer nothing in a remote store. `NodeStore.Links` is the C# face of them, and
  `WhereLinksTo(nodeId)` / `WhereLinksToUrl(url)` the query methods (`WhereLinksToMethod`; the text form takes the
  id as a string), which keep the query's order.
- **Not in it**: relations, drafts, plain strings that hold an address, CSS `url()`, and what a template writes.

## Mirrors (`DataStoreLocal.Mirrors.cs`, `MirrorRegistry`, `EmbeddedProperty`)

One embedded object shown in many lists (21 Dec 2026, from `plans/reusable-embedded-nodes.md` in the CMS repository,
whose *Built so far* has the measurements; the manual's §7, *Mirrors*). The content is kept in an embedded property of
a node of its own, and each list that shows it holds a mirror: an inner node with no content, only a mark. The engine
knows nothing of what such a node is (Web's `IReusableBlock` is the CMS's business). Facts that shape the code (tests:
`MirrorTests` in the CMS repository's `Relatude.DB.Tests`, timed by CoreBenchmarks' `mirror.*` and `embedded.*`):

- **The mark** is the internal base property `_mirrorOf` (`NodeConstants.SystemMirrorOfPropertyId`, a `Guid[]` of
  the node's id and the embedded property's id). It has no field in `TypedValues` and no default: it is held beside
  the fields, so no node pays for it, and `NodeDataAbstract.MirrorMark` is one type test where nothing is beside.
  `INodeData.MirrorOf` is the same as a `PropertyPath`. `NodeData.Mirror(id, type, mark)` makes one; stored, a mirror
  is the mark alone.
- **The registry** (`MirrorRegistry`, on `NodeTypesByIds.Mirrors`): which nodes hold mirrors and of which nodes, in
  memory, kept by the meta index's own walk of embedded lists (`countEmbedded`, at `Index`/`DeIndex`), an entry a
  host replaced whole. Saved with the state file, version 1004; a 1003 file is read as it is with an empty registry,
  as no database from before holds a mirror. `Any` is false in a database with none, and every new piece starts with
  that check.
- **Reads** resolve after the context has picked each node's version: `BeginMirrorRead(id | ids)` answers null when
  the registry is empty or names none of the nodes, else a `MirrorRead` begun under the read lock (the mirrored nodes
  read with the hosts) and used after it. `Resolve` hands the reader a copy of the host in which each mirror is the
  content (`MirrorRead.Shown`: the first inner node of the property named, in the version `OuterConverter.TryToShown`
  gives the reader, of a type the list takes, and no mirror itself) under the mirror's id with the mark still on it,
  or nothing where there is nothing to show. Wired in `readOne`, `readMany` and `PendingNodeData.Complete`
  (`IncludeUtil`), so reads by id, queries and includes alike. The cached host is never changed.
- **Writes** (`EmbeddedProperty.TransformFromOuterToInnerValue`, one walk with the abstract type rule, then
  `keepMirrors` only where what is written or stored holds a mirror): an inner node that carries the mark is stored
  as the mark alone (`refuseBadMark`: a mark that names no embedded property, or a list keyed by a property, is a
  `ValueConstraintException`); one written with no mark under a stored mirror's id is that mirror; a stored mirror
  the writer was not shown (`IsMirrorShown`) is kept, after the stored item before it, while the list has room, and
  dropped when its node is gone. `AreValuesEqual` takes a stored mirror and an item under its id as the same.
  A write by path into or through a mirror is refused (`ActionConverter.innerToWrite`), naming the node to write to.
- **The typed face** (`InnerNodeMap.cs`, `EmbeddedOne.cs`): `Embedded<T>.AddMirror(EmbeddedOne<TSource>)` adds the
  content with the mark so the list shows it at once, also in a list not yet read from the store (`_rawMirrors`);
  `AddMirror(PropertyPath, nodeType)` for code without the typed node; `MirrorOf(key)`; `NodeStore.GetMirrorHosts`
  over `IDataStore.GetMirrorHosts(nodeId, ctx)` (the hosts the context reads; a store without the registry throws
  `NotSupportedException`, the default method's, as an empty answer would say no node shows it; the CMS answers 409
  and its interface says it cannot tell). `GetMirrors(nodeId, ctx)` (21 Dec 2026, as the user asked) answers the
  `NodePath` of every mirror: the registry's hosts the context reads, in internal id order, each read with
  `BeginRead` (completed after the lock) in the version the context reads and walked as stored (`mirrorsIn`, every
  depth, a mirror's mark not walked into), so a node showing the content twice is there twice and a mirror held only
  by another version is not; `MirrorTests`' last two. `EmbeddedOne<T>` holds content and is never a mirror.
- **Content of any type** (21 Dec 2026, as the user asked, for Relatude.DB.Web's `IReusableBlock`, whose `Content` is
  `[EmbeddedProperty(InnerTypeIds = [the base node type's id])] EmbeddedOne<object>`, so a site needs no block type of
  its own): an embedded property naming `NodeConstants.BaseNodeTypeId` takes every inner node, and the generated code
  types it `object` (`CodeUtils.innerTypeName`; it wrote `Relatude.Datamodels.INode`, which no CLR type is).
  `AddMirror<TSource>` no longer asks `TSource : TValue`; where it is not, it makes the content's object and refuses
  one that is no `TValue` (`ArgumentException`). `ANodeHoldingContentOfAnyType…` in `MirrorTests`.
- **The link index**: `LinkExtractor` gives each mirror as a `NodeLinkKind.Mirror` link to its node and does not go
  into what it shows, so links and files inside the content are that node's own. `Bears`, `BearingProperties` and
  `Version` are as they were, so nothing is indexed again at the upgrade; a host whose type holds no link gets its
  index task from the registry's changes in the transaction (`MirrorRegistry.BeginTracking`/`TakeTouched`,
  `queueMirrorLinks`), not for the index's own system writes.
- **Not done by the engine**: who may add a mirror of what (the CMS checks that the user reads the node), text
  search of a host by the content it shows (the text is indexed once, with the node that keeps it), and mirrors in
  an `EmbeddedMap` keyed by a property.

## Stop words and search replacements (`SearchWords`)

A database's stop words (by language) and the word replacements of its searches (18 Dec 2026, as the user asked,
in place of both the fixed English and Norwegian list every index left out until that day and the index's own
counts deciding). Facts that shape the code (tests: `SearchWordsTests`, `HtmlTextTests`, `WordCountTests` in the CMS
repository's `Relatude.DB.Tests`, `InstallationSearchWordsTests` in its `Relatude.DB.Web.Tests`):

- **The store keeps the words in force with its index record** (`DataStoreLocal.SearchWords.cs`,
  `state/indexrecord.json`'s `SearchWords`): it tokenizes while it reads its log at an open, before it can read a
  node, so it never reads them from one. `IDataStore.GetSearchWords`, `SetSearchWords(SearchWords)` and
  `RebuildWordIndexes(progress)` (default methods that throw `NotSupported`, forwarded by `DataStoreSession`).
  With none ever set a database has no stop words: the engine has no list of its own.
- **`SearchWords`** (`Relatude.DB.DataStore/Common/SearchWords.cs`): `StopWords` by language key (`en`, `nb-no`,
  `*` for every language) and `Replacements` (rule lines); `Parse(stopWordsText, replacementsText)` reads a
  language a line (`en: the, and`; a line naming no language is `*`) and a rule a line (`bike, bicycle`: either
  finds both; `a, b => c`: the first look for the second), words made as the indexes hold them (`Word`, one token of
  `IndexUtil.Clean`); `AppliesTo(key, cultureCode)` (the code, its language, `*`; `no` is nb and nn; every list for
  no culture).
- **An index is told its stop words** (`WordIndexWords`, made per word index by `IndexFactory` through
  `DataStoreLocal.wordsOfIndex(uniqueKey, cultureId)`, set again by `applyStopWords`): an index of a culture gets
  the lists of that culture's code as the record holds it (`CultureCodes`, by culture id, as codes are not known
  while the store opens; refreshed only when the word indexes are made again, a culture made since added), the index
  of no culture every list. `IndexUtil.Clean`/`CleanToStrings` take the set (`SpanStringSet`) and neither index nor
  count a stop word; `TextIndex`, `CharArrayTrie` and `WordIndexLoader` pass their index's. `IWordIndex.StopWords`
  is what a search in that index leaves out: `StringProperty.TermsOf` gives it and the store's replacements to
  `TermSet.Parse`, which drops a stop word whether or not it carries `*` or `~` (the old list was dropped only from
  unmarked words, so the CMS's wildcard search for one found nothing).
- **Index and search must agree, so a word taken off is held.** `SetSearchWords` is in force at once and rebuilds
  nothing: a word added is left out of searches and of what is indexed from then on (the index keeps its old
  entries, unused; `AddedSinceRebuild`), and a word taken off stays a stop word (`Held`, by list key;
  `SearchWordsState.StillLeftOut`) until the word indexes are made again, as they lack it for everything indexed
  while it was one. A new stop word's stale postings and a memory trie's `Remove` of text tokenized otherwise are
  why nothing else is sound.
- **`RebuildWordIndexes`** empties every word index (`IWordIndex.Reset`: `TextIndex.ResetToEmpty`, a new
  `CharArrayTrie`, the wrapper's queued remove discarded) and fills it from the nodes under the write lock
  (`fillIndexes`, which reads only text-indexed types for the combined text index), the engines made durable every
  20,000 nodes so a persisted index's buffer goes to disk, then saves the indexes (`TextIndex` flushes all of an index
  filled again, as its manifest may claim the timestamp already). The record says `WordIndexesBeingMade` meanwhile:
  an open that reads it makes the indexes from the log (`rebuildIndexesFromOlderVersion`). A full rebuild from the
  log clears `Held` too (`resetStateAndIndexes`, not while open). Refused during a revert window.
- **Replacements are searches' alone**: `SearchTerm.Alternatives` (in `ToString`, which the set cache is keyed by),
  which both indexes' ranked and unranked searches look up beside the word, each alternative its own variations;
  `TextSample` marks them.
- **Relatude.DB.Web sets them from the installation node** (`Web/InstallationSearchWords.cs`):
  `IInstallation.SearchStopWords` (default `DefaultStopWords`, a short English and Norwegian list) and
  `SearchReplacements`; `Apply(db)` sets the store's where they differ, called by `SiteRootsPlugin.OnAfter` (a write
  of the installation node) and `SearchWordsOpenHandler` (an `IStoreOpenHandler` `AddRendering()` adds). With no
  installation node the defaults are set; `Node(db)` is the node of lowest id, as a database was found with two and
  a save went to one while the read took the other. The CMS's Settings › Search words edits them.
- Indexes made while the fixed list was left out are made again from the log at the next open (the index record's
  version 4, `DataStoreLocal.Cultures.cs`, only where a word index was persisted).

A property write that names revisions (`NodePropertyAction.RevisionIds`, passed by the index tasks and the two
index-clearing writes alone) goes into those revisions whatever the transaction's context reads
(`ActionConverter.revisionsNamed`). Tests: `RevisionTextIndexTests` in the CMS repository's `Relatude.DB.Tests`.
