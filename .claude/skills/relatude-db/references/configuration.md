# Configuration: relatude.db.json, ServerOptions and datamodel registration

Everything that is not your C# model. Three surfaces, and knowing which one owns what saves most of the confusion:

| Surface | Owns | Changes at |
|---|---|---|
| `relatude.db.json` | Storage, index engines, file stores, AI providers, datamodel sources, credentials | Deploy time (the admin UI never writes it) |
| `ServerOptions` in `Program.cs` | File converters, lifecycle callbacks, folder paths, a custom settings loader | Compile time |
| The admin UI | The same things as the JSON file — **it saves the difference into `relatude.db.overrides.json`**, merged over the JSON file at every start | Runtime |

## Contents

- [Where the file lives](#where-the-file-lives)
- [The shape of relatude.db.json](#the-shape-of-relatudedbjson)
- [Server level](#server-level)
- [Container level](#container-level)
- [LocalSettings: the engine knobs](#localsettings-the-engine-knobs)
- [Changes made in the admin UI: relatude.db.overrides.json](#changes-made-in-the-admin-ui-relatudedboverridesjson)
- [Custom settings: settings of the application's own](#custom-settings-settings-of-the-applications-own)
- [ServerOptions](#serveroptions)
- [The startup event order](#the-startup-event-order)
- [Registering a datamodel](#registering-a-datamodel)
- [Admin UI authentication](#admin-ui-authentication)
- [Pitfalls](#pitfalls)
- [Where to look in the source](#where-to-look-in-the-source)

## Where the file lives

`relatude.db.json` sits in **`Relatude.Settings/`** below the **root data folder**, which is `ServerOptions.DefaultDataFolderPath` resolved against the app's `ContentRootPath` — so by default `<app>/Relatude.Settings/relatude.db.json`. Relative paths inside it resolve against the root data folder, not against `Relatude.Settings/`. Two folders appear in the root data folder on first run: `Relatude.Data/` (this installation's data) and `Relatude.Data.Temp/` (scratch, emptied at every startup); older versions called them `relatude.db/` and `relatude.db.temp/` — the server renames the data folder at start and rewrites the paths in `relatude.db.json`/`relatude.db.overrides.json` that point into it (as text, comments kept), and deletes the old scratch folder. Older versions kept `relatude.db.json` in the root data folder itself (and briefly in `Relatude.Settings/db/`); the server moves such a file into `Relatude.Settings/` at start (text as-is, comments kept). If the move fails it is read and written in place with a start-up warning; if both files exist only the new one is read, with a warning about the old one. The CLI reads either place and never moves the file. Everything the admin UI edits is kept in two places: **the project** — the database's folder in `Relatude.Settings/` (`Relatude.Settings/` itself for the database without a `ShortName`, `Relatude.Settings/<ShortName>/` for one with; short names are unique and only one database can be without one), committed and deployed with the app — and what was **changed here** — `overrides/` on the database's storage (`Relatude.Data/overrides/` by default), on this installation only. The project holds `datamodel.json` (model changes), `logs/<key>.json` (custom log definitions, `db.CustomLogs`) and `graphql/<name>.json` (GraphQL endpoints); `overrides/` holds `relatude.db.overrides.json` (settings, default database only), `datamodel.overrides.json`, `logs/` and `graphql/`. The admin UI (and `CustomLogs.Create/Update/Delete`) writes only `overrides/`; **Changed here** (top right of the settings, Databases, Activity, Models, Logs, API and Scheduler pages) saves entries to the project, downloads them as files or undoes them. Model changes are merged per attribute (a value changed here replaces the project's, `null` takes it away); logs and endpoints whole (the definition here with the same key/id replaces the project's, a `{"$removed": true}` marker takes it away; saving what the project says removes the copy here). What the logs record stays in the database's log storage under `logs/<key>/`.

```csharp
builder.AddRelatudeDB(options => {
    options.DefaultDataFolderPath = "data";        // relative to ContentRootPath, or absolute
    options.DefaultTempFolderPath = "data/tmp";
});
```

**If the file does not exist it is created**, from `RelatudeDBServerSettings.CreateDefault()`. That default points at the bundled demo model (`Relatude.DB.Demo.Models` in the `Relatude.DB.NodeStore` assembly), not at yours — so a first run without a prepared file gives you a working store full of demo types. Replace the datamodel source, or write the file before first boot.

The file is read with `PropertyNameCaseInsensitive`, `ReadCommentHandling = Skip` (so `//` comments survive a *read*) and a `JsonStringEnumConverter` (so enums are written and read as names, not numbers). Property names are PascalCase — no camelCase policy is applied.

## The shape of relatude.db.json

One server, N containers (databases), each with its own IO providers, file stores and datamodel sources:

```jsonc
{
  "MasterUserName": "admin",              // lowercase — see the auth section
  "MasterPassword": "…",                  // plain text; prefer setting these from config, see below
  "TokenEncryptionSecret": "…",           // without it, logins do not survive a restart
  "Name": "Relatude.DB Server",
  "DefaultStoreId": "8f6b…",              // which container IRelatudeDB.AdminDB resolves to
  "DBAdminUIUrlPath": "/relatude.db",     // overrides the argument passed to UseRelatudeDB()

  "ContainerSettings": [
    {
      "Id": "8f6b…",
      "Name": "MyDatabase",
      "AutoOpen": true,                    // open at startup
      "WaitUntilOpen": false,              // true blocks startup until the store is open

      "IOSettings": [                      // the storage backends this container may use
        {
          "Id": "1a2b…",
          "Name": "Local disk",
          "IOType": "LocalDisk",           // Memory | LocalDisk | AzureBlobStorage
          "Path": "Relatude.Data"          // "~" is the root data folder; must stay under it
        }
      ],

      "IoDatabase": "1a2b…",               // transaction log — the source of truth
      "IoIndexes": null,                   // persisted index files; falls back to IoDatabase
      "IoBackup": "1a2b…",
      "IoLog": "1a2b…",
      "IoDatabaseSecondary": null,

      "AISettings": {                      // optional; required for semantic/vector search; per database
        "Name": "OpenAI",
        "TypeName": "…",
        "ApiKey": "…",
        "EmbeddingModel": "text-embedding-3-small",
        "ModelDimensions": 1536,
        "DefaultSemanticRatio": 0.5        // the vector index engine is chosen in LocalSettings, see below
      },

      "FileStoreSettings": [               // where FileValue bytes live
        {
          "Id": "…",
          "IoProviderId": "1a2b…",
          "StoreType": "MultiFile",        // SingleFile | MultiFile
          "MultiFileFolderDepth": 2,
          "SameHashSameFile": true,        // MultiFile only: one copy per content (hash + length); shared files are only removed by the unreferenced-files cleanup. New stores: true; absent from the JSON: false
          "HashAlgorithm": "SHA256"        // MultiFile only: MD5 | SHA256. New stores: SHA256; absent from the JSON: MD5 (a store from before keeps what it had). SingleFile ignores both
        }
      ],

      "DatamodelSources": [ /* see below */ ],
      "LocalSettings": { /* see below */ }
    }
  ]
}
```

An `IOSettings` entry is a *storage backend*; the `Io…` fields on the container point at one by id. That indirection is what lets the log, the indexes and the file bytes live in different places — local disk for indexes, Azure blob for files — without repeating connection details.

For `AzureBlobStorage`, the entry carries `BlobConnectionString`, `BlobContainerName` and `LockBlob` instead of `Path`. `LockBlob` locks the container against other processes with one lease on a `_lock` blob at its root: 15 s, renewed every 5 s, taken by the first write and let go when the database closes. A write in another process waits up to 20 s for it (then `FileLockedException`); reads take no lock. Leases older versions left on single blobs are broken in the admin UI under Files › Leases. For `LocalDisk`, a path starting with `~` is rooted at the root data folder, and a path that escapes it is rejected with "Path not under root".

## Server level

| Field | Meaning |
|---|---|
| `MasterUserName` / `MasterPassword` | The single admin-UI login. Plain text. |
| `TokenEncryptionSecret` | Key for the auth cookie. Unset → a random per-process key, so every restart logs everyone out. |
| `TokenCookieName`, `TokenCookieMaxAgeInSec`, `TokenCookieSecure`, `TokenCookieSameSite`, `TokenLockedToIP` | Cookie behaviour. Defaults are secure (`Secure`, `SameSite=Strict`, 10 days). |
| `Id` | Server id. Also the HMAC key for signed file URLs. |
| `Name`, `Description` | Cosmetic. |
| `DefaultStoreId` | Which container `IRelatudeDB.AdminDB` resolves to. |
| `DBAdminUIUrlPath` | Admin UI path. **Applied after** `UseRelatudeDB("/x")`, so the file wins. |
| `ContainerSettings` | The databases. |
| `DBSettingsFilePath` | Declared but never read in the current build. Ignore it. |
| `ShowErrorsInBrowser` | ASP.NET's error page for any failing request in the app, in every environment (a startup filter `AddRelatudeDB` adds; read per request). Every visitor sees it: off by default. |

## Container level

`AutoOpen` and `WaitUntilOpen` are the two that change startup behaviour:

- `AutoOpen: false` — the store is registered but not opened; open it from the admin UI.
- `WaitUntilOpen: true` — startup blocks until the store is open, and an open failure throws out of startup. With `false` (the default) the store opens on a thread-pool thread and requests arriving meanwhile get a **503 with a progress page**, which is what `RelatudeDBRuntime.IsReady` guards against in your own middleware.

## LocalSettings: the engine knobs

`SettingsLocal` is the per-store engine configuration. Every field has a working default; these are the ones worth knowing.

**Model-wide defaults** — they decide what indexing a property gets when its attribute says nothing:

| Field | Default | Effect |
|---|---|---|
| `EnableTextIndexByDefault` | `false`; `true` in the file `relatude new`/`init`, the admin UI and a first start write | BM25 keyword indexing for types that say nothing. Off, `WhereSearch` and `Search` find nothing in them. Changing it makes the indexes again from the log at the next open, and nodes stored before their type was text indexed are then indexed in the background |
| `EnableSemanticIndexByDefault` | `false` | Vector indexing likewise |
| `EnableInstantTextIndexingByDefault` | `false` | Text index written in the transaction instead of by the background queue |
| `DefaultCultureCode` | `null` | Culture for the empty culture id |
| `DefaultReadAccess` | `Everyone` | Who reads a node when neither it nor its type names a read group |
| `DefaultWriteAccess` | `Everyone` | Who makes, changes, publishes and deletes a node when neither it nor its type names an edit or publish group |
| `DefaultFileStore` | unset | Which `FileStoreSettings` entry `FileValue` bytes go to; unset = an implicit `MultiFile` store on `IoDatabase` (one copy per upload, MD5). New installations (`CreateDefault()`, `relatude new`/`init`, a database added in the admin UI) get a `MultiFile` store with `SameHashSameFile` + `SHA256`, named here. Files already uploaded keep reading from the store they recorded (the implicit one is `Guid.Empty`); to move them, or to bring old files up to a store's new hash / one copy per content, use Storage › File storage › Rewrite files… (one target store; its hash and SameHashSameFile are chosen there and saved as its settings) or `DataStoreLocal.RewriteFilesAsync(toStoreId)` - every file whose property uploads into that store, from wherever it is - or `RewriteFilesAsync(fromStoreId, toStoreId)` (old copies stay until the unreferenced-files cleanup) |

**Index engines** — each index kind has a list of engines it may run on and a default id that picks one; the empty guid is the memory index (resident, saved with the state snapshot, otherwise rebuilt from the log at every open):

```jsonc
"LocalSettings": {
  "ValueIndexes":  [ { "Id": "4d1f…", "TypeName": "Native", "MaxMemoryUsageInMb": 256 } ],
  "TextIndexes":   [ { "Id": "9b2c…", "TypeName": "Native", "MaxMemoryUsageInMb": 256 } ],
  "VectorIndexes": [ { "Id": "e7a0…", "TypeName": "HNSW",   "MaxMemoryUsageInMb": 512 } ],
  "DefaultValueIndex":  "4d1f…",
  "DefaultTextIndex":   "9b2c…",
  "DefaultVectorIndex": "00000000-0000-0000-0000-000000000000"
}
```

| Field | Values | Default |
|---|---|---|
| `ValueIndexes[].TypeName` | `Native`, or a custom `IValueIndexEngine` type name | — |
| `TextIndexes[].TypeName` | `Native`, or a custom `ITextIndexEngine` type name | — |
| `VectorIndexes[].TypeName` | `IVS`, `HNSW`, or a custom `ISemanticIndexEngine` type name | — |
| `…[].MaxMemoryUsageInMb` | int; `0` = as little as the engine can | `256` |
| `DefaultValueIndex` / `DefaultTextIndex` / `DefaultVectorIndex` | an engine `Id`, or the empty guid for memory | empty (memory) |
| `PersistedQueueStoreEngine` | `Memory`, `Native` | `Native` |
| `PersistedValueIndexFolderPath` | path | beside the data |

Only the engines the defaults point at are created; the other entries wait to be chosen. Each engine writes to its own folder below the index folder, named by its `Id`, so two `Native` engines with different budgets can coexist. A property that asks for `IndexStorageType.Persisted` while its kind defaults to memory stays in memory — the store logs a note at open. A fresh `relatude.db.json` (from the server or `relatude init`) seeds one `Native` value engine and one `Native` text engine; a plain `new SettingsLocal()` in code has no engines and keeps everything in memory. Files from before this shape (`PersistedValueIndexEngine`, `UsePersisted…ByDefault`, `AISettings.IndexType`/`IndexCacheSizeInMb`) are migrated once by the loader, and the old per-type engine folders under `indexes/` are deleted at the first open, so those indexes rebuild from the log once.

The memory budget is per engine and applies to what the engine can bound: the Native value engine's page cache and write buffers, the Native text index's decoded-block cache, IVS's cluster cache, HNSW's float mirror (the graph is always resident — a budget below it is exceeded with a log warning). Changing it never invalidates an engine's files.

**Durability and flushing** — the defaults favour throughput; raise them for stricter durability:

`FlushDiskOnEveryTransactionByDefault` (`false`), `ForceDiskFlushAfterActionCountLimit` (10 000), `AutoFlushDiskInBackground` (`true`), `AutoFlushDiskIntervalInSeconds` (1), `DeepFlushDisk` (`false`), `DelayAutoDiskFlushIfBusy` (`true`).

**Housekeeping**: `TaskQueueSpeed` (0-100, default 90; the Tasks page Speed slider saves it - longer rounds, shorter pauses and a higher busy limit as it rises; never stops or slows a started batch); `AutoSaveIndexStates` + interval and action-count bounds; `AutoBackUp` with `NoHourly/Daily/Weekly/Monthly/YearlyBackUps` retention (the first backup of each of the last N periods; backups run once per period of the finest generation above 0, so `NoHourlyBackUps: 0` means no hourly backups, only daily ones, and all five at 0 means no automatic backup); `AutoTruncate` for log compaction; `AutoPurgeCache`; `NodeCacheSizeGb` / `SetCacheSizeGb` (1 GB each).

**Diagnostics**: `WriteSystemLogConsole` (`true`), `ThrowOnBadLogFile` / `ThrowOnBadStateFile` (`false` — a corrupt state file is rebuilt from the log rather than thrown).

**Scheduled jobs** — `Schedules` runs *jobs* at set intervals, through the task queue (so nothing runs while `AutoDequeTasks` is off). The database registers `backup`, `delete-old-backups`, `truncate-log`, `delete-old-log-files`, `save-state`, `purge-caches`, `reindex-text` and `delete-unreferenced-files`; the application adds its own with `db.Jobs.Add(name, async ctx => …, description, argumentHelp)` in `OnStoreInit` (`ctx.Argument`, `ctx.CancellationToken`, `ctx.Report(line)`, `ctx.Progress(pct)`), and starts one from code with `db.Jobs.Run(name, argument)`:

```jsonc
"Schedules": [
  { "Id": "2f6d0c1e-5a7b-4c39-9f0e-0b3c2d1e4f50", "Job": "backup", "Unit": "Days", "At": "02:00" },
  { "Id": "e09a5b6c-7d8e-4f90-a1b2-c3d4e5f60718", "Job": "send-digest", "Every": 15, "Unit": "Minutes",
    "At": "08:00", "Until": "18:00", "Days": "Mon-Fri", "TimeZone": "Europe/Oslo" }
]
```

`Unit` is `Seconds`/`Minutes`/`Hours` (repeat from `At` until `Until` each day, cron-style), `Days`/`Weeks` (one run at `At`; `Days` = `Mon,Wed,Fri` or `Mon-Fri`, a week without days is Mondays) or `Months` (`DayOfMonth` 1-31, 31 = last day). `TimeZone` is an IANA id, empty = the server's (UTC on most cloud hosts). `RunMissed` (default `true`) runs one catch-up after downtime; `Enabled`, `Name`, `Argument` as named. A schedule naming an unregistered job skips with the reason rather than failing. The admin UI's *Tasks › Scheduler* page edits the list (saved in `relatude.db.overrides.json`), shows next/last runs and history (`state/schedules.json`), and runs tasks by hand. A long run holds only its own queue slot; with the Activity page's Tasks log on, each run is an entry there (job name, trigger, duration, report or error).

`FilePrefix` prefixes every file this store owns, which is what lets two containers share one folder.

## Overriding settings from configuration

Any setting in `relatude.db.json` can be overridden from standard ASP.NET configuration. At startup the server merges the `RelatudeDB` section — from `appsettings.json`, `appsettings.{Environment}.json`, environment variables, user secrets, Key Vault, anything the host reads — over the loaded file. The section has the same shape as `relatude.db.json`.

```jsonc
// appsettings.Development.json
{
  "RelatudeDB": {
    "MasterUserName": "admin",
    "ContainerSettings": [ { "LocalSettings": { "AutoBackUp": false } } ]
  }
}
```

Environment variable form: `RelatudeDB__MasterPassword=…`. User secrets: `dotnet user-secrets set RelatudeDB:TokenEncryptionSecret …`. **This is the intended home for credentials** — user secrets in development, environment variables or a vault in production, and `relatude.db.json` never holds them.

Merge rules:

- Objects merge key by key; scalars replace. Keys are case-insensitive; values are coerced to the setting's type (`"true"`, `"2.5"`, enum names).
- Array elements match on `Id` when the overlay element gives one, on position otherwise; unmatched elements are appended. Overlays can change and add but not remove, and cannot set null (a JSON null is invisible to `IConfiguration`).
- Unrecognized keys, read-only keys and unparsable values are warned about at startup and skipped — never a crash, never silent.
- The startup log lists every overridden key path (paths only, never values). Overriding `Id` or `DefaultStoreId` re-identifies an object and draws an explicit warning.

**Overridden values are never written to a file.** Before the admin UI saves (into `relatude.db.overrides.json`, next section), the server restores every overridden key to the value the files gave it (`SettingsOverlay.RemoveOverridesBeforeSave`), so configuration-supplied secrets do not leak into either file. Consequence: while a key is overridden, editing it in the admin UI would have no lasting effect, so the settings pages lock it.

The overlay applies after `SettingsLoader.ReadAsync()` and before `OnServerSettingsInit`, so callbacks see merged settings, and it composes with a custom `SettingsLoader`. `ServerOptions.ConfigurationSectionName` renames the section; `null` disables it.

**The default database's storage without its ids** (`RelatudeDB:DefaultStore`, for hosts running an app they did not build): `BlobConnectionString` + `BlobContainerName` point every storage provider the default database uses (database, indexes, backup, log, file stores) at one leased blob container, turn a secondary log off (it would write the primary's blobs there) and give a store without a provider one; `IndexFolderPath` sets its `LocalSettings.PersistedValueIndexFolderPath` (on App Service for Linux keep it off `/home`, which old and new containers share during a restart). Expanded into ordinary overrides at every apply (`DefaultStoreStorage.FragmentFor`), so never saved, locked in the UI, followed by the overrides-file location; the section's own keys still win. Source: `NodeServer/Settings/DefaultStoreStorage.cs`.

## Changes made in the admin UI: relatude.db.overrides.json

The settings pages never write `relatude.db.json`. Every save compares the settings in force with `relatude.db.json` as it was read and writes only the difference to `relatude.db.overrides.json`, kept with the default database (the one `DefaultStoreId` names) in an `overrides/` folder at the root of its primary storage provider: beside its `data/`/`state/` folders on local disk (by default `relatude.db/overrides/relatude.db.overrides.json`), a blob under `overrides/` in its container on Azure, in memory for a memory database. A file an older version left at the storage root is moved into `overrides/` at the next start. The database is found in `relatude.db.json` + configuration only, never via the overrides file itself, so an admin-UI change to the default database's folder leaves the file in place until that change is moved into `relatude.db.json` (then the file follows). Unreachable storage at start: the server starts without the file and refuses saves. `ServerOptions.SettingsOverridesFilePath` names a disk file instead; `UseSettingsOverridesFile = false` sends saves to `relatude.db.json` as before. Layers at every start, each over the one before: `relatude.db.json` → the overrides file → the `RelatudeDB` configuration section → `OnServerSettingsInit` / `OnContainerSettingsInit` / `OnStoreSettingsInit`. A save takes the last two off again first, so configuration secrets and values forced by code never land in either file, and the settings pages lock both.

Same shape as `relatude.db.json`, only changed keys. List elements match on `Id`: a changed element is its `Id` plus changed fields, an added one is written whole with `"$added": true`, a removed one is `{ "Id": …, "$removed": true }`; lists without ids are written whole; a dictionary that lost a key is written whole with `"$replace": true`. A change to an element `relatude.db.json` no longer has is warned about and skipped. Invalid JSON stops the start (the next save would otherwise overwrite it).

The settings pages tag every field with where its value comes from — *built in*, *project* (`relatude.db.json`), *changed here* (`relatude.db.overrides.json`), *locked by appsettings*, *locked by code*. A click on the tag shows what every layer says and in which file, with **Undo** and, in Development, **Save to project**. List elements are tagged *added here*, and removed ones are named under the list. In Development a save bar has **Save to project** beside **Save**: it leaves here secrets and what usually differs between installations (memory budgets, folders; `SettingDefinition.StaysHere`, and `ICustomSettingsDefinition.StaysHere` for sets of your own). **Changed here: N** (top right) lists the file beside what the project says: **Save to project** (configuration-decided entries are never moved; the file is rewritten by the loader, so comments go), **Download for the project** (the main button outside Development) or **Undo** (put back what `relatude.db.json` says). Programmatically: `RelatudeDBServer.MoveOverridesIntoSettingsFile(paths)`. The CLI reads the file too (`--overrides <file>`), and `relatude settings` reports what it changes.

**Changed here** in the menu under Server lists everything the admin UI changed on the installation. **Download for the project** in it is for one whose `Relatude.Settings/` the next deployment replaces. It takes settings, custom settings, model changes, log and GraphQL definitions and `RuntimeTypes` files, and gives a zip of the application's own files with the chosen entries merged in, each at its path relative to the application's folder, plus `relatude-changes.md` (what each file holds, files to delete by hand, secrets). Nothing on the server is written; configuration-decided entries are never exported and secrets start unselected. Unzip over the project, review, deploy. At the next start every change the project's files now say the same as is removed and logged: settings and custom settings when read, model changes, log and endpoint definitions when their database opens; configuration-decided entries and runtime types are left alone. Programmatically: `SettingsFileTextWith`, `CustomSettingsSet.SettingsTextWith`, `DatamodelOverridesFile.SettingsTextWith`, `LayeredDefinitions.SettingsAfterMove`.

## Custom settings: settings of the application's own

An application registers its own settings classes; each set gets a tab in the admin UI (beside **Server settings**, or beside each database's **Settings** for a set per database), is layered exactly like the server's own settings, and is read as `db.Settings.Get<T>()` (`NodeStore.Settings`, a `NodeStoreSettings`; also `TryGet`, `IsRegistered`) or `server.CustomSettings.Get<T>(storeId?)` without a store.

```csharp
public class WebshopSettings { public string Currency { get; set; } = "NOK"; public string? PaymentApiKey { get; set; } }
public class WebshopSettingsDefinition : ICustomSettingsDefinition<WebshopSettings> {   // Relatude.DB.NodeServer.Settings
    public string FileKey => "webshop";                                  // names the files and config section; [A-Za-z0-9_-], unique
    public string Title => "Webshop";                                    // the tab
    public CustomSettingsScope Scope => CustomSettingsScope.Database;    // or Server
    public SettingGroupDefinition[] Groups => [ new() { Id = "prices", Title = "Prices", Settings = [
        new() { Path = "Currency", Label = "Currency", Help = "...", Applies = SettingApplies.Live },
        new() { Path = "PaymentApiKey", Label = "Payment API key", Secret = true, Help = "...", Applies = SettingApplies.Live } ] } ];
    public void OnInit(WebshopSettings s, NodeStoreContainerSettingsBase? database) { }  // optional CODE layer
}
builder.AddRelatudeDB(o => o.AddCustomSettings(new WebshopSettingsDefinition()));      // or AddSingleton<ICustomSettingsDefinition, ...>()
```

- `Groups` uses the same `SettingGroupDefinition`/`SettingDefinition`/`SettingListDefinition` as the built-in catalog; `Path` is a property path into the class (nested objects dotted, list elements need a `Guid Id`). Left out, every property is shown, labelled from `[DisplayName]`/`[Description]`, `[PasswordPropertyText(true)]` = secret. `Applies` defaults to `Reopen` - say `Live` for values read on use.
- Layers: `new T()` → the project `Relatude.Settings/{FileKey}.json` (per database: `Relatude.Settings/{ShortName}/{FileKey}.json`) → changed here `{FileKey}.overrides.json` (server: beside `relatude.db.overrides.json`; per database: `overrides/` on its storage; a `SettingsPatch` diff) → `RelatudeDB:CustomSettings:{FileKey}` (all databases) and `RelatudeDB:CustomSettings:Databases:{ShortName|Id}:{FileKey}` → `OnInit`. Saves strip config and code first; the tab has **Save to project** as the settings pages do.
- `Get<T>()` returns the object in force; a save replaces it (never mutates), so re-read rather than cache, and don't mutate it. A wrong definition (bad key, duplicate key/type, unknown `Path`) throws at `StartAsync`; invalid JSON in a set's file makes `Get<T>()` throw.
- Source: `NodeServer/Settings/CustomSettings*.cs`, `RelatudeDBServer.CustomSettings.cs`, `UI/UISettingsCustom.cs`, `NodeStore/Nodes/NodeStoreSettings.cs`.

## ServerOptions

Everything configurable from `Program.cs`:

```csharp
builder.AddRelatudeDB(options => {

    // File conversion — optional: tried before the built-in image and video converters
    options.FileConverters.Add(new SkiaImageConverter(1));   // adds AVIF, for example

    // Folders
    options.DefaultDataFolderPath = "data";
    options.DefaultTempFolderPath = "data/tmp";

    // Replace the JSON file entirely (database-backed settings, key vault, tests…)
    options.SettingsLoader = new MySettingsLoader();

    // The configuration section merged over the settings ("RelatudeDB"; null disables)
    options.ConfigurationSectionName = "RelatudeDB";

    // Lifecycle callbacks — see the order below
    options.OnServerSettingsInit    = settings => { };
    options.OnContainerSettingsInit = container => { };
    options.OnStoreSettingsInit     = (local, container) => { };
    options.OnDatamodelInit         = (dm, container) => { };
    options.OnStoreInit             = db => { };
    options.OnStoreOpen             = db => { };
    options.OnStoreOpenBackground   = db => { };
    options.OnStoreClose            = db => { };
});
```

`ISettingsLoader` is two methods — `Task<RelatudeDBServerSettings> ReadAsync()` and `Task WriteAsync(settings)` — so replacing the file with configuration, a database or a secret store is a small class. The default is `LocalSettingsLoaderFile`.

**Every callback is wrapped in a try/catch by the server.** An exception inside one is written to the startup log and swallowed; it does not stop the server. So a callback that quietly fails looks like "my code never ran" — check the startup log in the admin UI rather than expecting a crash.

## The startup event order

```
AddRelatudeDB(options)                     ← options captured
        ↓
StartRelatudeDB() / UseRelatudeDB()
        ↓
temp folder emptied
        ↓
SettingsLoader.ReadAsync()                 ← relatude.db.json read (created if missing)
        ↓
RelatudeDB configuration section merged    ← appsettings, environment variables, user secrets
        ↓
OnServerSettingsInit(serverSettings)       ← last chance to change credentials, container list
        ↓
   for each container:
        OnContainerSettingsInit(container)  ← IO providers, file stores, datamodel sources
        OnStoreSettingsInit(local, container) ← engine knobs
        ↓
   for each container with AutoOpen:
        loadDatamodel()                     ← DatamodelSources from the JSON are applied
        OnDatamodelInit(datamodel, container) ← add types from code here
        ↓
        store constructed
        OnStoreInit(store)                  ← register transaction plugins, task runners
        ↓
        store opens
        OnStoreOpen(store)                  ← blocking
        OnStoreOpenBackground(store)        ← thread pool; seeding belongs here
        ↓
app.Lifetime.ApplicationStopping → Shutdown() → OnStoreClose(store)
```

Two consequences worth carrying:

- **Secrets belong in the `RelatudeDB` configuration section**, not hard-coded in `OnServerSettingsInit`. Both are stripped again before saves - what a callback changes is recorded at start, locked on the settings pages and never written to `relatude.db.json` or `relatude.db.overrides.json` - but a callback means the secret lives in source code.

- **`OnStoreOpenBackground` is where seeding goes.** `OnStoreOpen` blocks the open, so heavy work there delays every request behind the startup progress page.

  ```csharp
  options.OnStoreOpenBackground = db => ShopSeeder.SeedIfEmpty(db, 1000, 1000);
  ```

## Registering a datamodel

Three ways, and they **compose** — the JSON sources are loaded first, then the models by convention are added, then `OnDatamodelInit` runs against the same `Datamodel` object, so code adds to what the file declared. A type added twice is added once.

### By convention

The server adds to every datamodel each class and interface of the application's own assembly in a namespace with the parts `Relatude.Models` or `Models.Relatude` next to each other, after at least one part of the application's own (`VenueApp.Relatude.Models`, `VenueApp.Relatude.Models.Blocks`, `VenueApp.Models.Relatude`; `DatamodelExtensions.IsModelNamespace(ns)`). Keep the model in a folder named `Relatude.Models` and only models there. `options.ModelsByConvention = false` turns it off; `dm.AddModelsByConvention(assembly)` does the same for a class library. A type moved into such a namespace keeps its nodes only when `[Node(Id = "…")]` (relations `[Relation(Id = "…")]`) pins the id it had: ids are derived from the full name.

### In relatude.db.json

```jsonc
"DatamodelSources": [
  {
    "Id": "…",
    "Name": "VenueApp",
    "Type": "CompiledTypes",
    "Namespace": "VenueApp.Relatude.Models",   // or a pattern: "VenueApp.Relatude.Models.*" takes it and every namespace under it
    "Reference": "VenueApp"           // assembly name; null means the current project (the entry assembly)
  },
  {
    "Id": "…",
    "Name": "Native",                 // the engine's own model, IName among it; relatude new/init write it
    "Type": "CompiledTypes",
    "Namespace": "Relatude.DB.Native.Models",
    "Reference": "Relatude.DB.NodeStore"
  }
]
```

| `Type` | What it does | Status |
|---|---|---|
| `CompiledTypes` | `Assembly.Load(Reference)` — or the entry assembly when `Reference` is null — then adds every type in `Namespace`. Called `AssemblyNameReference`, then `TypeReference`, before September 2026; both still read, and a settings file carrying one is rewritten to `CompiledTypes` on load. The single-type `TypeNameReference` kind was removed then | **works** |
| `RuntimeTypes` | Model files on disk read at open: a serialised `Datamodel` from `Filepath` (file or folder; empty = a folder of its own, `Relatude.Data/modelsources/{Name}` — `Models/Json` before October 2026), or from `Reference` via the IO provider named by `FileIO`. Called `JsonFile`, then `TextFiles`, before September 2026. A `TextFiles` source could also hold `.cs` files compiled at open, chosen by `FileFormat`; that kind is gone, and a source of any of the old file kinds is **dropped from the settings file when it is loaded** | **works** |

`SourceCodePath` (CompiledTypes only) names the folder with the C# files so the admin UI model editor can write to them; `GenerateModelFile` on top hands that folder to the editor, which deletes and regenerates every file in it at activation (asking first when a file lacks the `// <auto-generated>` marker). A failing source throws `Failed to load datamodel source {id}` and the container does not open.

`Namespace` matching is **exact, not by prefix** — types in `VenueApp.Relatude.Models.Sub` are not picked up by a source naming `VenueApp.Relatude.Models`. Add a second source per namespace, or use a pattern.

### In code

```csharp
builder.AddRelatudeDB(options => {
    options.OnDatamodelInit = (dm, container) => {
        dm.AddNamespace<ISystemUser>();     // the engine's own model: users, groups, cultures, IName
        dm.AddNamespace<ITicket>();         // every node & relation type in ITicket's namespace
        dm.Add<IInvoice>();                 // one type, plus everything it references
        dm.Add(typeof(IReceipt));
        dm.AddAssembly(typeof(ITicket).Assembly, "Ticketing.Billing");
        dm.AddModelsByConvention(typeof(ITicket).Assembly);   // a class library's *.Relatude.Models
    };
});
```

With more than one container, branch on the second argument:

```csharp
options.OnDatamodelInit = (dm, container) => {
    if (container.Name == "Catalog") dm.AddNamespace<IProduct>();
    else dm.AddNamespace<IAuditEntry>();
};
```

### Which to use

- **Code** when the model ships with the app, which is the common case. It is refactor-safe, it fails at compile time rather than at boot, and there is no file to keep in sync with a rename.
- **JSON** when the model must change without a rebuild, when different deployments of the same binary carry different models, or when you want the admin UI to manage sources.

Either way the built model is the same, and the admin UI's datamodel browser is how you confirm what actually landed.

### AutoDeduceRelations

A static, process-wide flag: `DatamodelSource.AutoDeduceRelations`, off by default, set before the database opens. When **off**, a plain node-typed property with no relation declaration becomes a `Reference`/`References` property. When **on**, such properties are turned into auto-created relations instead — the old behaviour. Turn it on only to keep an existing model working; new models should declare relations explicitly. Until September 2026 it was a per-source key in `relatude.db.json`; that key is now ignored.

### Other rules

- `Add<T>(includeAllReferencedModels: true)` is the default, so adding one type pulls in the types it points at — not the types it inherits.
- Every type a node type inherits must be in the datamodel, or the build fails. That includes the engine's `IName`, which every named type inherits (`datamodels.md`, "Node names"): `dm.Add<IName>()` adds it alone, `dm.AddNamespace<ISystemUser>()` or the `Relatude.DB.Native.Models` source above the engine's whole model.
- Static classes, enums and anything marked `[Exclude]` are skipped.
- A non-interface node type **must** have a parameterless constructor, or `Add` throws naming the type.
- Two types hashing to the same id throw `Different types have same Id` — that is the signal to pin `[Node(Id = …)]`.
- Adding to an initialised datamodel throws. `OnDatamodelInit` is the window.

## Admin UI authentication

**There is no auto-created admin user, and no credentials are printed anywhere.** `MasterUserName` and `MasterPassword` are `null` until you set them, and logging in without them throws "No master user configured on the server." Set them in `relatude.db.json`, or — better — in the `RelatudeDB` configuration section (user secrets in development, environment variables in production).

Three details that cost people time:

- **The stored user name must be lowercase.** The check is `username.ToLower() != settings.MasterUserName`, so a stored `"Admin"` can never match any input.
- **The password is compared verbatim, in plain text**, and stored that way in the file. Keep the file out of source control (`.gitignore` already lists it) and prefer injecting the credentials at startup.
- **Set `TokenEncryptionSecret`.** Without it the server generates a random key per process, so every restart invalidates every session cookie.

Failed logins are rate limited per IP (30 per minute). Only the admin UI and its API are protected — `requireAuthentication` returns false for every URL outside the admin root, so your own endpoints are unaffected.

## Pitfalls

- **A missing `relatude.db.json` is created with the demo model**, not yours. A store full of `Relatude.DB.Demo.Models` types means the file was never configured.
- **The admin UI does not write `relatude.db.json`**: saves go to `relatude.db.overrides.json` as a difference, so a deployment that replaces `relatude.db.json` keeps what was changed in the UI, and an override silently beats a later edit of the same key in `relatude.db.json`. Comments and formatting in `relatude.db.json` are lost only when entries are moved into it from the Overrides dialog (it is rewritten through `WriteAsync`).
- **`DBAdminUIUrlPath` in the file overrides `UseRelatudeDB("/path")` in code**, because it is applied after the settings load.
- **Datamodel namespace matching is exact**, not prefix-based.
- **Three of the six `DatamodelSourceType` values throw `NotImplementedException`.**
- **Lifecycle callbacks never crash the server** — exceptions are logged to the startup log and swallowed.
- **Seeding in `OnStoreOpen` blocks the store from opening.** Use `OnStoreOpenBackground`.
- **`WaitUntilOpen: false` means requests can arrive before the store is open**, answered with a 503 progress page. Gate your own middleware on `RelatudeDBRuntime.IsReady`.
- **A `Default…Index` of the empty guid keeps that whole index kind in memory, whatever engines are listed** — and a property asking for `IndexStorageType.Persisted` then stays in memory too. The startup log says so; nothing else will. A `Default…Index` naming an id that is not in its list stops the database from opening, by name.
- **File converters are code-only.** No JSON setting adds them.
- **A key overridden from configuration cannot be changed in the admin UI** — the edit is stripped before the save and configuration wins on the next load. The startup log lists the overridden paths.
- **Configuration overlays cannot remove array elements or set a value to null.** Change the file itself for that.

## Where to look in the source

| Topic | Source path |
|---|---|
| `ServerOptions`, startup sequence, event raising | `src/Relatude.DB.NodeServer/NodeServer/RelatudeDBServer.cs` |
| Server / container settings shape | `src/Relatude.DB.NodeServer/NodeServer/Settings/` |
| Engine knobs | `src/Relatude.DB.DataStoreLocal/DataStores/SettingsLocal.cs` |
| Reading and writing the JSON file | `src/Relatude.DB.NodeServer/NodeServer/ISettingsLoader.cs` |
| Configuration section overlay, strip-on-write | `src/Relatude.DB.NodeServer/NodeServer/Settings/SettingsOverlay.cs` |
| Defaults (file names, folders, admin path) | `src/Relatude.DB.NodeServer/Defaults.cs` |
| Datamodel sources and how each is loaded | `src/Relatude.DB.NodeServer/NodeServer/DatamodelSource.cs`, `NodeStoreContainer.cs` |
| Adding types from code | `src/Relatude.DB.NodeStore/Datamodels/DatamodelExtensions.cs` |
| IO providers | `src/Relatude.DB.NodeServer/NodeServer/IOSettings.cs` |
| Admin authentication | `src/Relatude.DB.NodeServer/NodeServer/SimpleAuthentication.cs` |
| `AddRelatudeDB` / `UseRelatudeDB` | `src/Relatude.DB.NodeServer/AddUse.cs` |
