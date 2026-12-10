using Microsoft.AspNetCore.Hosting.Server;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.FileConversion;
using Relatude.DB.IO;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer.API;
using Relatude.DB.NodeServer.Settings;
using Relatude.DB.NodeServer.UI;
using Relatude.DB.Tasks;
using Relatude.DB.Web;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.NodeServer;
/// <summary>
/// Represents the main server for managing and interacting with Relatude database containers and services.
/// </summary>
/// <remarks>The <see cref="RelatudeDBServer"/> class provides functionality to initialize, configure, and manage
/// database containers, authentication, and other server-related operations. It supports automatic opening of database
/// containers, event handling for store lifecycle events, and integration with I/O providers.  This class is
/// designed to be the central entry point for interacting with the Relatude database system. It includes methods for
/// starting the server, managing containers, and retrieving resources such as I/O providers.  <para> To use this
/// class, ensure that the server is properly initialized by calling <see cref="StartAsync"/>. Attempting to access
/// certain properties or methods before initialization may result in exceptions. </para></remarks>
public partial class RelatudeDBServer {
    DateTime _initialized = DateTime.UtcNow;
    public RelatudeDBServer(string? urlPath) {
        setApiUrlRoot(urlPath);
    }
    void setApiUrlRoot(string? urlPath) {
        if (urlPath == null) urlPath = Defaults.AdminUrlRoot;
        if (!string.IsNullOrWhiteSpace(urlPath)) ApiUrlRoot = urlPath;
        if (ApiUrlRoot.EndsWith('/')) ApiUrlRoot = ApiUrlRoot[0..^1];
        if (!ApiUrlRoot.StartsWith('/') && ApiUrlRoot.Length > 0) ApiUrlRoot = '/' + ApiUrlRoot;
        Console.WriteLine("Relatude.DB Admin UI set to: " + ApiUrlRoot);
    }
    public TimeSpan UpTime => DateTime.UtcNow - _initialized;
    // simple startup log to help with debugging startup issues
    readonly Queue<Tuple<DateTime, string>> _serverLog = [];
    public void Log(string msg) {
        lock (_serverLog) {
            while (_serverLog.Count >= 1000) _serverLog.Dequeue();
            _serverLog.Enqueue(new(DateTime.UtcNow, msg));
        }
    }
    public Tuple<DateTime, string>[] GetStartUpLog() { lock (_serverLog) { return _serverLog.ToArray(); } }
    public void ClearStartUpLog() { lock (_serverLog) { _serverLog.Clear(); } }

    static object _traceLock = new();
    public static void Trace(string msg) {
        lock (_traceLock) {
            Console.ForegroundColor = ConsoleColor.DarkBlue;
            Console.Write("relatude.server: ");
            Console.ResetColor();
            Console.WriteLine(msg);
        }
    }

    ServerAPIMapper? _api;
    string _rootDataFolderPath = string.Empty;
    IIOProvider? _tempIO;
    public IIOProvider TempIO => Validator.ThrowIfNull(_tempIO);
    ISettingsLoader? _settingsLoader;
    SettingsOverlay? _settingsOverlay;
    /// <summary>The configuration section merged over the settings file, when there is one. The admin
    /// UI asks it which settings it may not offer to edit, since configuration wins at every start.</summary>
    internal SettingsOverlay? ConfigurationOverlay => _settingsOverlay;
    Dictionary<Guid, IIOProvider> _ios = [];
    /// <summary>
    /// The id of the provider over the website project folder (the host's content root). It is not
    /// part of any settings: every server has exactly one, under this fixed id, so the admin UI can
    /// browse and edit the project's own files next to the database storage.
    /// </summary>
    public static readonly Guid ProjectRootIOId = new("5b1f0c2e-7a34-4d8e-9c61-0f2a6e3b8d47");
    IOProviderDisk? _projectRootIO;
    /// <summary>The provider over the website project folder, see <see cref="ProjectRootIOId"/>. A
    /// plain folder provider: any file system name is a legal key and folders carry no database
    /// descriptions.</summary>
    public IOProviderDisk ProjectRootIO => Validator.ThrowIfNull(_projectRootIO);
    ServerFolder[] _serverFolders = [];
    /// <summary>The app root, then %HOME%, the Azure App Service log folder and the temp folder where they exist.</summary>
    public IReadOnlyList<ServerFolder> ServerFolders => _serverFolders;
    /// <summary>
    /// Drops one cached provider, so the next lookup rebuilds it from its current settings. Editing a
    /// provider in the admin UI has no effect without this: the instance is built once and kept, and
    /// even reopening the database would hand back the one pointing at the old folder or container.
    /// Anything still holding the old instance keeps working off it until it lets go.
    /// </summary>
    internal void ForgetIOProvider(Guid ioId) {
        IIOProvider? forgotten;
        lock (_ios) _ios.Remove(ioId, out forgotten);
        if (forgotten != null) retireIOCounters([forgotten]);
    }
    public void ResetIOProviders() {
        IIOProvider[] forgotten;
        lock (_ios) {
            forgotten = [.. _ios.Values];
            _ios.Clear();
        }
        retireIOCounters(forgotten);
        // nothing uses them any more; a stream a store left open would keep its file, or its blob lease, held against the reopen
        foreach (var io in forgotten) {
            try { io.CloseAllOpenStreams(); } catch { }
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
    IOCounters _retiredIOCounters;
    readonly object _retiredIOCountersLock = new();
    void retireIOCounters(IEnumerable<IIOProvider> providers) {
        var counted = default(IOCounters);
        foreach (var io in providers) {
            try { counted += io.Counters; } catch { }
        }
        lock (_retiredIOCountersLock) _retiredIOCounters += counted;
    }
    public IOActivityReport GetIOActivity() {
        KeyValuePair<Guid, IIOProvider>[] ios;
        lock (_ios) ios = [.. _ios];
        var settings = _serverSettings.ContainerSettings?.SelectMany(c => c.IOSettings ?? []).ToArray() ?? [];
        var providers = new List<IOProviderCounters>();
        foreach (var (id, io) in ios) {
            var setting = settings.FirstOrDefault(s => s.Id == id);
            var name = string.IsNullOrEmpty(setting?.Name) ? id.ToString() : setting.Name;
            providers.Add(new(id, name, setting?.IOType ?? IOTypes.LocalDisk, io.Counters));
        }
        if (_tempIO != null) providers.Add(new(Guid.Empty, "Temporary files", IOTypes.LocalDisk, _tempIO.Counters));
        foreach (var folder in _serverFolders) providers.Add(new(folder.Id, folder.Name, IOTypes.LocalDisk, folder.IO.Counters));
        IOCounters total;
        lock (_retiredIOCountersLock) total = _retiredIOCounters;
        foreach (var p in providers) total += p.Counters;
        return new(total, [.. providers]);
    }

    public ServerOptions? Options { get; private set; }

    // Captured on the way through StartAsync so that a soft restart can redo the settings load, and
    // a stop can signal the host, without holding on to the WebApplication itself.
    IHostApplicationLifetime? _lifetime;
    IConfiguration? _configuration;

    SimpleAuthentication? _authentication;
    public SimpleAuthentication Authentication {
        get {
            if (_authentication == null) throw new Exception("Authentication not initialized. Make sure to call RelatudeDBServer.StartAsync() before using the server.");
            return _authentication;
        }
    }
    LicenseLogin? _licenseLogin;
    /// <summary>This installation's side of Relatude.License: sign-in with a Relatude.License account, and the heartbeat.</summary>
    public LicenseLogin LicenseLogin {
        get {
            if (_licenseLogin == null) throw new Exception("LicenseLogin not initialized. Make sure to call RelatudeDBServer.StartAsync() before using the server.");
            return _licenseLogin;
        }
    }
    internal string RootDataFolderPath => _rootDataFolderPath;
    /// <summary>
    /// Where the settings are read from, for people: the file of the default loader relative to the root
    /// data folder - Relatude.Settings/relatude.db.json, or an older place while a move out of the
    /// old place fails - unless the settings name a file of their own, as a custom loader's may.
    /// </summary>
    internal string SettingsFileDisplay {
        get {
            if (!string.IsNullOrWhiteSpace(_serverSettings.DBSettingsFilePath)) return _serverSettings.DBSettingsFilePath;
            if (_settingsLoader is LocalSettingsLoaderFile file) return SettingsFileLocation.Display(file.FilePath, _rootDataFolderPath);
            return Defaults.SettingsFileName;
        }
    }
    internal string DefaultSubDataFolderPath => InstallationFolders.PathIn(_rootDataFolderPath, Defaults.DataFolderPath);
    public string ApiUrlRoot { get; private set; } = string.Empty;
    internal string ApiUrlPublic => ApiUrlRoot + "/auth/";
    RelatudeDBServerSettings _serverSettings = new() { Id = Guid.NewGuid(), Name = "Relatude.DB Server" };
    public RelatudeDBServerSettings Settings => _serverSettings;
    public Dictionary<Guid, NodeStoreContainer> Containers = [];
    /// <summary>
    /// A snapshot of the current containers. The dictionary itself is mutated while the server runs
    /// (the admin UI adds and removes databases), so anything that iterates it - shutdown above all,
    /// which must not skip a database because the collection changed - has to copy first.
    /// Writers hold the same lock: <c>lock (Containers)</c>.
    /// </summary>
    public NodeStoreContainer[] GetContainers() {
        lock (Containers) return Containers.Values.ToArray();
    }
    NodeStoreContainer[] _containersToAutoOpen = [];
    NodeStoreContainer? _defaultContainer = null;
    public bool DefaultStoreIsOpenOrOpening() => _defaultContainer != null && _defaultContainer.IsOpenOrOpening();
    public bool DefaultStoreIsOpen() => _defaultContainer != null && _defaultContainer.IsOpen();
    public NodeStoreContainer? DefaultContainer => _defaultContainer;
    public DataStoreOpeningStatus GetOpeningStatus() {
        try {
            if (_defaultContainer?.Store == null) return new DataStoreOpeningStatus(0, 0, 0);
            if (_defaultContainer.Store.Datastore.State != DataStoreState.Opening) return new DataStoreOpeningStatus(100, 0, 0);
            return _defaultContainer.Store.Datastore.GetOpeningStatus();
        } catch (Exception err) {
            Log("Error occurred during progress estimate: " + err.Message);
            return new DataStoreOpeningStatus(0, 0, 0);
        }
    }
    public async Task StartAsync(WebApplication app, ServerOptions options) {
        Options = options;
        _lifetime = app.Lifetime;
        _configuration = app.Configuration;
        _environmentName = app.Environment.EnvironmentName;
        registerCustomSettings(app.Services); // a definition that is wrong stops the start before anything is read
        _datamodelInitializers = [.. app.Services.GetServices<IDatamodelInitializer>()];
        _applicationAssembly = applicationAssemblyOf(app.Environment.ApplicationName);
        _storeInitializers = [.. app.Services.GetServices<IStoreInitializer>()];
        _storeOpenHandlers = [.. app.Services.GetServices<IStoreOpenHandler>()];
        AdminUILinks = [.. app.Services.GetServices<IAdminUILink>()];

        var dataFolderPath = options.DefaultDataFolderPath;
        var tempFolderPath = options.DefaultTempFolderPath;
        var settings = options.SettingsLoader;

        _serverLog.Clear();
        Log("Server starting up.");
        var environmentRoot = app.Environment.ContentRootPath;
        _serverFolders = ServerFolderFinder.Find(environmentRoot);
        _projectRootIO = _serverFolders[0].IO;
        if (string.IsNullOrEmpty(dataFolderPath)) dataFolderPath = string.Empty;
        dataFolderPath = dataFolderPath.EnsureDirectorySeparatorChar();
        if (!System.IO.Path.IsPathRooted(dataFolderPath)) dataFolderPath = environmentRoot.SuperPathCombine(dataFolderPath);
        _rootDataFolderPath = dataFolderPath;

        if (tempFolderPath == null) {
            tempFolderPath = InstallationFolders.NameIn(environmentRoot, Defaults.TempFolderPath);
            DataFolderMigration.RemoveLegacyTempFolder(environmentRoot, Log);
        }
        if (!Path.IsPathRooted(tempFolderPath)) tempFolderPath = environmentRoot.SuperPathCombine(tempFolderPath);
        _tempIO = new IOProviderDisk(tempFolderPath);
        var tempFiles = _tempIO.GetFiles();
        var tempSize = tempFiles.Sum(f => f.Size);
        var tempCount = tempFiles.Length;
        if (tempCount == 0) Log("No temp files found to clean.");
        else Log($"Cleaning temp folder, found {tempCount} file(s) and {tempSize.ToByteString()}.");
        foreach (var file in tempFiles) {
            try { TempIO.DeleteFileIfItExists(file.KeyOf()); } catch { }
        }
        // Relatude.Settings/relatude.db.json; one an older version kept elsewhere is moved there first
        _settingsLoader = settings ?? new LocalSettingsLoaderFile(SettingsFileLocation.Find(_rootDataFolderPath,
            msg => { Log(msg); Console.WriteLine("relatude.db: " + msg); }, startupWarning));
        // and the data folder an older version called relatude.db is Relatude.Data, before anything reads it
        DataFolderMigration.Run(_rootDataFolderPath, (_settingsLoader as LocalSettingsLoaderFile)?.FilePath,
            msg => { Log(msg); Console.WriteLine("relatude.db: " + msg); }, startupWarning);
        if (tempCount == 0) Log("Loading settings using: " + _settingsLoader.GetType().FullName);
        await loadSettingsAndCreateContainersAsync(firstStart: true);
        cleanUploadFolders();
        prepareAutoOpen();
        _startingUp = true; // a database that holds the start up fails it, and that leaves no process to restart
        try {
            runAutoOpen();
        } finally {
            _startingUp = false;
        }
        _authentication = new(this);
        _licenseLogin = new(this);
        _licenseLogin.StartHeartbeat(); // reports in only once the license and API keys are set; harmless without them
        // The host stops in two steps: ApplicationStopping fires *before* the web server drains the
        // requests that are still running, and ApplicationStopped after the last one has completed.
        // The first flushes and then closes the databases in the background as soon as the running
        // requests are done or ServerOptions.ShutdownDrainTimeout runs out; the second only waits for
        // that close. Waiting for ApplicationStopped itself kept the files held for as long as a long
        // request lasted, and not at all when the host ended the process before it got there.
        // Crash-safety does not depend on any of this — the WAL replay rebuilds anything lost —
        // but a clean stop avoids the replay cost on the next start.
        app.Lifetime.ApplicationStopping.Register(BeginShutdown);
        app.Lifetime.ApplicationStopped.Register(Shutdown);
        // Last resort for a host that leaves without running its lifetime callbacks at all
        // (Environment.Exit, an unhandled exception on the main thread). Shutdown only ever runs
        // once, so this is a no-op in a normal stop.
        AppDomain.CurrentDomain.ProcessExit += onProcessExit;
    }
    void onProcessExit(object? sender, EventArgs e) {
        try { Shutdown(); } catch { }
    }
    /// <summary>
    /// Reads the settings file and the overrides file, applies the <c>IConfiguration</c> overlay on top
    /// of them and builds a container for every database they describe (the layers are described in
    /// RelatudeDBServer.SettingsLayers.cs). Split out of <see cref="StartAsync"/> so that
    /// <see cref="SoftRestartAsync"/> can redo exactly this much and no more: everything around it -
    /// the temp folder, the middleware, the lifetime hooks - is bound to the host and belongs to the
    /// process, not to a reload.
    /// </summary>
    async Task loadSettingsAndCreateContainersAsync(bool firstStart) {
        var sw = Stopwatch.StartNew();
        // the configuration section is read first, though it is merged last: where the overrides file
        // is kept follows the default database as relatude.db.json and configuration describe it
        _settingsOverlay = null;
        if (Options?.ConfigurationSectionName != null && _configuration != null) {
            _settingsOverlay = SettingsOverlay.Create(_configuration, Options.ConfigurationSectionName,
                Log, msg => { Log(msg); Console.Error.WriteLine("relatude.db: " + msg); });
        }
        _serverSettings = await readSettingsFilesAsync();
        Log("Settings loaded in " + sw.Elapsed.TotalMilliseconds.To1000N() + " ms. Found " + (_serverSettings.ContainerSettings?.Length ?? 0) + " container(s)."
            + (_overridesFile == null ? "" : " Changes made in the admin UI are kept in " + _overridesFile.Display + "."));
        if (_settingsOverlay != null) _serverSettings = _settingsOverlay.Apply(_serverSettings);
        // after the overlay is applied, which is when it knows what it decides
        if (_overridesFile != null) removeRedundantOverrides(_overridesFile);
        shareOverridesFileProvider();
        if (_serverSettings.DBAdminUIUrlPath != null) {
            if (firstStart) {
                setApiUrlRoot(_serverSettings.DBAdminUIUrlPath);
            } else if (!isCurrentApiUrlRoot(_serverSettings.DBAdminUIUrlPath)) {
                // the admin routes were mapped once, at startup, against the path as it was then
                Log("The admin UI URL path has changed to \"" + _serverSettings.DBAdminUIUrlPath + "\", but the routes are"
                    + " already mapped on \"" + ApiUrlRoot + "\". The new path only takes effect after a full process restart.");
            }
        }
        raiseServerSettingsInitRecorded();
        if (_serverSettings.ContainerSettings != null) {
            foreach (var containerSettings in _serverSettings.ContainerSettings) {
                RaiseContainerSettingsInitRecorded(containerSettings);
                var container = new NodeStoreContainer(containerSettings, this);
                lock (Containers) Containers.Add(containerSettings.Id, container);
                if (containerSettings.Id == _serverSettings.DefaultStoreId) _defaultContainer = container;
            }
        }
        warnAboutShortNames();
        // the application's own settings, layered like the ones above and read from beside their files
        _customSettings?.Reload();
    }
    bool isCurrentApiUrlRoot(string urlPath) {
        if (string.IsNullOrWhiteSpace(urlPath)) return true; // an empty path leaves the root untouched
        if (urlPath.EndsWith('/')) urlPath = urlPath[0..^1];
        if (!urlPath.StartsWith('/') && urlPath.Length > 0) urlPath = '/' + urlPath;
        return string.Equals(urlPath, ApiUrlRoot, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>
    /// Drops what is left in the upload temp folders. An upload is written there and moved onto its
    /// real key only when the last byte has arrived (see UIFileTransfer), so anything still lying there is
    /// the remains of one that never finished - and nothing can be in flight this early. Runs off
    /// the startup thread: listing a blob container is a network call and no database waits on it.
    /// </summary>
    void cleanUploadFolders() {
        var ioIds = (_serverSettings.ContainerSettings ?? []).SelectMany(c => c.IOSettings ?? []).Select(s => s.Id).Distinct().ToArray();
        _ = Task.Run(async () => {
            var ios = new List<IIOProvider>();
            foreach (var folder in _serverFolders) ios.Add(folder.IO);
            foreach (var ioId in ioIds) {
                try {
                    if (TryGetIO(ioId, out var io)) ios.Add(io);
                } catch { } // a provider that cannot even be created is not this method's problem
            }
            var deleted = 0;
            foreach (var io in ios) {
                try {
                    var folder = await io.GetFolderAsync([FileKeyUtility.UploadFolderName], false, true);
                    foreach (var file in folder.Files) {
                        io.DeleteFileIfItExists(file.KeyOf());
                        deleted++;
                    }
                } catch (Exception error) {
                    Log("Could not clean the upload folder of one storage: " + error.Message);
                }
            }
            if (deleted > 0) Log("Deleted " + deleted + " unfinished upload file(s).");
        });
    }
    /// <summary>
    /// Works out which databases open by themselves and publishes the count. Separate from
    /// <see cref="runAutoOpen"/> because a soft restart has to raise the count - which is what puts
    /// the "opening" page in front of the application - before it lets requests back in.
    /// </summary>
    void prepareAutoOpen() {
        _containersToAutoOpen = GetContainers().Where(c => c.Settings.AutoOpen).ToArray();
        Log("AutoOpen is enabled for " + _containersToAutoOpen.Length + " database(s).");
        _remaingToAutoOpenCount = _containersToAutoOpen.Length;
    }
    void runAutoOpen() {
        foreach (var container in _containersToAutoOpen) {
            if (container.Settings.WaitUntilOpen) {
                Log("Opening \"" + container.Settings.Name + "\".");
                autoOpenContainer(container, true);
            } else {
                Log("Initiating asynchronous opening of \"" + container.Settings.Name + "\".");
                ThreadPool.QueueUserWorkItem((NodeStoreContainer container) => autoOpenContainer(container, false), container, true);
            }
        }
    }
    // 0 = running, 1 = stopping (quiesced, the databases are still open), 2 = stopped (disposed)
    int _shutdownPhase = 0;
    /// <summary>True once the host has begun stopping. No new database is opened from this point on.</summary>
    public bool IsShuttingDown => Volatile.Read(ref _shutdownPhase) > 0;
    /// <summary>True once every database has been disposed by <see cref="Shutdown"/>.</summary>
    public bool IsShutDown => Volatile.Read(ref _shutdownPhase) > 1;
    // completed by the close BeginShutdown starts; there from the start, so a Shutdown racing BeginShutdown waits for it too
    readonly TaskCompletionSource _shutdownClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>
    /// First phase of a graceful stop, registered on <c>IHostApplicationLifetime.ApplicationStopping</c>:
    /// no new database is opened from here on, every open one is flushed, and then they are closed in
    /// the background as soon as the application requests still running have finished, or
    /// <see cref="ServerOptions.ShutdownDrainTimeout"/> has run out - so the files are released early
    /// even when the host ends the process before <see cref="Shutdown"/> is called.
    /// Safe to call more than once; only the first call does anything.
    /// </summary>
    public void BeginShutdown() {
        if (Interlocked.CompareExchange(ref _shutdownPhase, 1, 0) != 0) return; // already stopping or stopped
        try {
            try { _licenseLogin?.Dispose(); } catch { } // no heartbeat on databases that are closing
            endAllRecovery(); // a recovery waiting for its next step would reopen a database behind the shutdown
            stopHandoverTimer();
            logShutdown("Server stopping, flushing databases.");
            foreach (var container in GetContainers()) {
                if (container.Store?.Datastore is DataStoreLocal local) local.NoteInProcessJournal("told to stop by the host");
                if (!container.IsOpen()) continue;
                var sw = Stopwatch.StartNew();
                try {
                    container.Store!.Datastore.Maintenance(MaintenanceAction.FlushDisk);
                    logShutdown("Flushed \"" + container.Settings.Name + "\" in " + sw.Elapsed.TotalMilliseconds.To1000N() + " ms.");
                } catch (Exception err) {
                    logShutdown("Error flushing \"" + container.Settings.Name + "\": " + err.Message);
                }
            }
        } finally {
            _ = Task.Run(() => {
                try { closeForShutdown(); } finally { _shutdownClosed.TrySetResult(); }
            });
        }
    }
    void closeForShutdown() {
        var sw = Stopwatch.StartNew();
        var timeout = Options?.ShutdownTimeout ?? ServerOptions.DefaultShutdownTimeout;
        var drain = Options?.ShutdownDrainTimeout ?? ServerOptions.DefaultShutdownDrainTimeout;
        try {
            if (!waitForRequestsInFlight(drain < TimeSpan.Zero ? TimeSpan.Zero : drain)) {
                logShutdown(RequestsInFlight + " application request(s) still running after " + sw.Elapsed.TotalSeconds.To1000N()
                    + " s, closing the databases anyway.");
            }
            waitForAutoOpenToComplete(timeout - sw.Elapsed);
            var stillClosing = closeAllContainers(timeout - sw.Elapsed);
            if (stillClosing == 0) {
                logShutdown("All databases closed in " + sw.Elapsed.TotalSeconds.To1000N() + " s.");
            } else {
                logShutdown("Timed out after " + sw.Elapsed.TotalSeconds.To1000N() + " s waiting for "
                    + stillClosing + " database(s) to close, leaving them to the log replay on the next start. "
                    + "Raise ServerOptions.ShutdownTimeout (and HostOptions.ShutdownTimeout with it) if this repeats.");
            }
        } catch (Exception err) {
            logShutdown("Error closing the databases: " + err.Message);
        }
    }
    bool waitForRequestsInFlight(TimeSpan timeout) {
        var sw = Stopwatch.StartNew();
        while (RequestsInFlight > 0 && sw.Elapsed < timeout) Thread.Sleep(10);
        return RequestsInFlight == 0;
    }
    /// <summary>
    /// Waits for the close <see cref="BeginShutdown"/> started: every database container disposed,
    /// pending writes flushed and the index engines committed. Registered on
    /// <c>IHostApplicationLifetime.ApplicationStopped</c>, which fires once the last request has
    /// drained; a host that is never started (the CLI) calls this directly instead.
    /// The containers are closed in parallel so one slow database cannot eat the whole shutdown
    /// budget (<see cref="ServerOptions.ShutdownTimeout"/>) of the others. Safe to call more than
    /// once; only the first call does anything.
    /// </summary>
    public void Shutdown() {
        BeginShutdown(); // a no-op when ApplicationStopping already ran
        if (Interlocked.CompareExchange(ref _shutdownPhase, 2, 1) != 1) return; // another thread is disposing, or it is already done
        var timeout = Options?.ShutdownTimeout ?? ServerOptions.DefaultShutdownTimeout;
        // never a second close next to the one under way: the same stores would be disposed from two threads
        if (!_shutdownClosed.Task.Wait(timeout + TimeSpan.FromSeconds(1))) {
            logShutdown("The databases are still closing after " + timeout.TotalSeconds.To1000N() + " s, leaving the rest to the log replay on the next start.");
        }
    }
    /// <summary>
    /// Closes every container in parallel, so that one slow database cannot eat the whole budget of
    /// the others, and returns how many were still closing when the budget ran out. Shared by the
    /// host shutdown and by <see cref="SoftRestartAsync"/>, which needs exactly the same care.
    /// </summary>
    int closeAllContainers(TimeSpan timeout) {
        if (timeout < TimeSpan.FromSeconds(1)) timeout = TimeSpan.FromSeconds(1);
        var closing = GetContainers().Select(c => Task.Run(() => closeContainerOnShutdown(c, timeout))).ToArray();
        if (Task.WaitAll(closing, timeout)) return 0;
        return closing.Count(t => !t.IsCompleted);
    }
    void closeContainerOnShutdown(NodeStoreContainer container, TimeSpan waitForOpening) {
        var sw = Stopwatch.StartNew();
        try {
            if (!container.CloseForShutdown(waitForOpening)) return; // nothing was open
            logShutdown("Closed \"" + container.Settings.Name + "\" in " + sw.Elapsed.TotalMilliseconds.To1000N() + " ms.");
        } catch (Exception err) {
            logShutdown("Error disposing \"" + container.Settings.Name + "\": " + err.Message);
        }
    }
    /// <summary>
    /// Gives an auto-open that is still running a chance to land before the databases are disposed:
    /// a store that never reached the Open state cannot be flushed, and disposing it mid-replay pulls
    /// the WAL and the indexes out from under the opening thread. <see cref="BeginShutdown"/> has
    /// already told the pending opens to skip, so this normally returns at once.
    /// </summary>
    void waitForAutoOpenToComplete(TimeSpan timeout) {
        if (!AnyRemaingToAutoOpenIncludingFailed) return;
        var sw = Stopwatch.StartNew();
        var budget = timeout / 2; // the other half is for the closing itself
        while (AnyRemaingToAutoOpenIncludingFailed && sw.Elapsed < budget) Thread.Sleep(20);
        if (AnyRemaingToAutoOpenIncludingFailed) {
            logShutdown("Still opening " + Interlocked.CompareExchange(ref _remaingToAutoOpenCount, 0, 0)
                + " database(s) after " + sw.Elapsed.TotalSeconds.To1000N() + " s, closing anyway.");
        }
    }
    // the in-memory server log cannot be read once the process is gone, so shutdown also traces
    void logShutdown(string msg) {
        Log(msg);
        Trace(msg);
    }
    int _remaingToAutoOpenCount = 0;
    public bool AnyRemaingToAutoOpenIncludingFailed => Interlocked.CompareExchange(ref _remaingToAutoOpenCount, 0, 0) > 0;


    void autoOpenContainer(NodeStoreContainer container, bool throwException) {
        try {
            var sw = Stopwatch.StartNew();
            container.StartUpException = null;
            container.StartUpExceptionDateTimeUTC = null;
            Thread.Sleep(300); // give some time for the server to finish starting up
            if (IsShuttingDown) {
                // a start immediately followed by a stop: opening now would leave a database open
                // behind the shutdown that has already disposed the others
                Log("Server is shutting down, skipped opening \"" + container.Settings.Name + "\".");
                return;
            }
            openWaitingForAnotherProcessIfNeeded(container);
            Log("Database \"" + container.Settings.Name + "\" opened in " + sw.Elapsed.TotalMilliseconds.To1000N() + " ms.");
        } catch (Exception err) {
            container.StartUpException = err;
            container.StartUpExceptionDateTimeUTC = DateTime.UtcNow;
            Log("An error occurred while opening \"" + container.Settings.Name + "\". " + err.Message);
            Console.WriteLine(err.Message);
            onAutoOpenFailed(container, err, failsTheStart: throwException && _startingUp);
            if (throwException) throw;
        } finally {
            Interlocked.Decrement(ref _remaingToAutoOpenCount);
        }
    }
    /// <summary>
    /// Opens a database, and while the only thing wrong is that another process still holds its files,
    /// waits and opens again.
    /// <para>The individual file opens already wait (see <c>FileOpenRetry</c>), so reaching this means
    /// a whole open attempt failed on a lock. That happens on any host that starts the new process
    /// before the old one has finished stopping - Azure App Service does it by default (overlapped
    /// recycle), and a container deploy or an IIS worker swap can do the same. Without this the
    /// database would record a start-up exception and stay closed until someone opened it by hand,
    /// even though the lock cleared seconds later.</para>
    /// </summary>
    void openWaitingForAnotherProcessIfNeeded(NodeStoreContainer container) {
        var budget = Options?.AutoOpenRetryTimeout ?? ServerOptions.DefaultAutoOpenRetryTimeout;
        var name = container.Settings.Name;
        Retry.Run(container.Open,
            // a shutdown that starts mid-wait ends it: the database must not be reopened behind it
            isTransient: err => FileOpenRetry.IsSharingViolation(err) && !IsShuttingDown,
            timeout: budget,
            onWaitStarted: (_, err) => Log("Database \"" + name + "\" is held by another process, waiting up to "
                + budget.TotalSeconds.To1000N() + " s before giving up. " + err.Message),
            onWaitEnded: (attempts, elapsed) => Log("Database \"" + name + "\" opened on attempt " + attempts
                + " after waiting " + elapsed.TotalSeconds.To1000N() + " s for another process to release it."));
    }

    public NodeStore GetStore(Guid storeId) {
        if (!Containers.TryGetValue(storeId, out var container)) throw new Exception("Container not found.");
        if (container.Store == null) throw new Exception("Store not initialized. ");
        return container.Store;
    }
    internal void RaiseEventServerSettingsInit( RelatudeDBServerSettings serverSettings ) {
        if (Options?.OnServerSettingsInit == null) return;
        try {
            Options.OnServerSettingsInit(serverSettings);
        } catch (Exception err) {
            Log("Error occurred during OnServerSettingsInit event: " + err.Message);
        }
    }
    internal void RaiseEventContainerSettingsInit(NodeStoreContainerSettings containerSettings) {
        if (Options?.OnContainerSettingsInit == null) return;
        try {
            Options.OnContainerSettingsInit(containerSettings);
        } catch (Exception err) {
            Log("Error occurred during OnContainerSettingsInit event: " + err.Message);
        }
    }
    internal void RaiseEventStoreSettingsInit(SettingsLocal storeSettings, NodeStoreContainerSettingsBase containerSettings) {
        if (Options?.OnStoreSettingsInit == null) return;
        try {
            Options.OnStoreSettingsInit(storeSettings, containerSettings);
        } catch (Exception err) {
            Log("Error occurred during OnStoreSettingsInit event: " + err.Message);
        }
    }
    IDatamodelInitializer[] _datamodelInitializers = [];
    System.Reflection.Assembly? _applicationAssembly;
    static System.Reflection.Assembly? applicationAssemblyOf(string? name) {
        try {
            if (!string.IsNullOrEmpty(name)) return System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(name));
        } catch {
            // a host named for no assembly: the one the process started in is the application's
        }
        return System.Reflection.Assembly.GetEntryAssembly();
    }
    // A failure stops the open: a model left half built failed later on what it lacked, never saying why.
    internal void RaiseEventDatamodelInit(Datamodel datamodel, NodeStoreContainerSettingsBase containerSettings) {
        if (Options?.ModelsByConvention != false && _applicationAssembly != null) {
            try {
                datamodel.AddModelsByConvention(_applicationAssembly);
            } catch (Exception err) {
                throw datamodelInitFailed("adding the models of " + _applicationAssembly.GetName().Name
                    + " in its *.Relatude.Models.* and *.Models.Relatude.* namespaces", err);
            }
        }
        try {
            Options?.OnDatamodelInit?.Invoke(datamodel, containerSettings);
        } catch (Exception err) {
            throw datamodelInitFailed("OnDatamodelInit", err);
        }
        foreach (var initializer in _datamodelInitializers) {
            try {
                initializer.Initialize(datamodel, containerSettings);
            } catch (Exception err) {
                throw datamodelInitFailed("the datamodel initializer " + initializer.GetType().FullName, err);
            }
        }
    }
    static Exception datamodelInitFailed(string where, Exception err)
        => new("The datamodel could not be built: " + where + " failed. " + err.Message, err);
    IStoreInitializer[] _storeInitializers = [];
    internal void RaiseEventStoreInit(NodeStoreContainer nodeStoreContainer, NodeStore store) {
        try {
            Options?.OnStoreInit?.Invoke(store);
        } catch (Exception err) {
            Log("Error occurred during OnStoreInit event: " + err.Message);
        }
        foreach (var initializer in _storeInitializers) {
            try {
                initializer.Initialize(store);
            } catch (Exception err) {
                Log("Error occurred in the store initializer " + initializer.GetType().FullName + ": " + err.Message);
            }
        }
    }
    internal void RaiseEventStoreOpen(NodeStoreContainer nodeStoreContainer, NodeStore store) {
        if (Options?.OnStoreOpen != null) {
            try {
                Options.OnStoreOpen(store);
            } catch (Exception err) {
                Log("Error occurred during OnStoreOpen event: " + err.Message);
            }
        }
        if (Options?.OnStoreOpenBackground != null) {
            ThreadPool.QueueUserWorkItem((_) => {
                try {
                    Options.OnStoreOpenBackground(store);
                } catch (Exception err) {
                    Log("Error occurred during OnStoreOpenBackground event: " + err.Message);
                }
            });
        }
        if (_storeOpenHandlers.Length > 0) {
            // one after the other, in the order registered: a library's handler may build on what an earlier one did
            var handlers = _storeOpenHandlers;
            _ = Task.Run(async () => {
                foreach (var handler in handlers) {
                    try {
                        await handler.OpenedAsync(store);
                    } catch (Exception err) {
                        Log("Error occurred in the store open handler " + handler.GetType().FullName + ": " + err.Message);
                    }
                }
            });
        }
    }
    IStoreOpenHandler[] _storeOpenHandlers = [];

    /// <summary>The links libraries add to the admin UI's menu (<see cref="IAdminUILink"/> services), read as the server starts.</summary>
    public IReadOnlyList<IAdminUILink> AdminUILinks { get; private set; } = [];
    internal void RaiseEventStoreClose(NodeStoreContainer nodeStoreContainer, NodeStore store) {
        if (Options?.OnStoreClose == null) return;
        try {
            Options.OnStoreClose(store);
        } catch (Exception err) {
            Log("Error occurred during OnStoreClose event: " + err.Message);
        }
    }
    public bool TryGetIO(Guid ioId, [MaybeNullWhen(false)] out IIOProvider io) {
        foreach (var folder in _serverFolders) {
            if (folder.Id != ioId) continue;
            io = folder.IO;
            return true;
        }
        lock (_ios) {
            if (_ios.TryGetValue(ioId, out io)) return true;
            var settings = _serverSettings.ContainerSettings?.SelectMany(c => c.IOSettings ?? [])?.FirstOrDefault(s => s.Id == ioId); // a database may have no list at all
            if (settings == null) return false;
            io = IOSettings.Create(settings, _rootDataFolderPath);
            try {
                _ios.Add(ioId, io);
            } catch (Exception ex) {
                var msg = $"Failed to create IOProvider {settings.Name} [{ioId}]: {ex.Message}";
                throw new Exception(msg, ex);
            }
            return _ios.TryGetValue(ioId, out io);
        }
    }
    public IIOProvider? GetOrNullIO(Guid? id) {
        if (id == null) return null;
        return GetIO(id.Value);
    }
    public IIOProvider GetIO(Guid id) {
        if (!TryGetIO(id, out var io)) throw new Exception("IOProvider not found");
        return io;
    }
    internal void MapAdminAPI(WebApplication app) {
        if (_api != null) throw new Exception("API already mapped.");
        _api = new ServerAPIMapper(this);
        _api.MapSimpleAPI(app);
        UI = new UIServer(this, app.Services.GetService<Operations.OperationRegistry>() ?? new Operations.OperationRegistry());
        UI.Map(app);
    }
    public UIServer? UI { get; private set; }
    GraphQL.GraphQLEndpointServer? _graphQL;
    /// <summary>The GraphQL endpoints defined per database (graphql/*.json), served by <see cref="GraphQL.GraphQLEndpointServer.Middleware"/>.</summary>
    public GraphQL.GraphQLEndpointServer GraphQL => _graphQL ??= new GraphQL.GraphQLEndpointServer(this);
    InfoEndpoint? _info;
    /// <summary>The info path (InfoUrlPath, /-info/): the bot check pages carry and the reports it sends, served by <see cref="InfoEndpoint.Middleware"/>.</summary>
    public InfoEndpoint Info => _info ??= new InfoEndpoint(this);
}
public class ServerOptions {
    public static string DefaultFileRootUrl => "/files";

    /// <summary>
    /// Gets or sets the callback that is invoked when the server settings are initialized.
    /// This is called after SettingsLoader.ReadAsync() is called, and before any containers are opened.
    /// The default settings loader reads Relatude.Settings/relatude.db.json below the root data folder, but can be overridden by setting the SettingsLoader property.
    /// It is a good place to programmatically modify the server settings before any containers are opened.
    /// </summary>
    public Action<RelatudeDBServerSettings>? OnServerSettingsInit { get; set; }

    /// <summary>
    /// Gets or sets the callback that is invoked when the container settings are initialized.
    /// This is called after SettingsLoader.ReadAsync() is called, and before any containers are opened.
    /// The default settings loader reads Relatude.Settings/relatude.db.json below the root data folder, but can be overridden by setting the SettingsLoader property.
    /// It is a good place to programmatically modify the container settings before any containers are opened.
    /// </summary>
    public Action<NodeStoreContainerSettings>? OnContainerSettingsInit { get; set; }

    /// <summary>
    /// Gets or sets the callback that is invoked when the store settings are initialized.
    /// This is called after SettingsLoader.ReadAsync() is called, and before any containers are opened.
    /// The default settings loader reads Relatude.Settings/relatude.db.json below the root data folder, but can be overridden by setting the SettingsLoader property.
    /// It is a good place to programmatically modify the store settings before any containers are opened.
    /// </summary>
    public Action<SettingsLocal, NodeStoreContainerSettingsBase>? OnStoreSettingsInit { get; set; }

    /// <summary>
    /// Gets or sets the callback that is invoked when a new datamodel is initialized.
    /// This is called every time a new datamodel is initialized, and before it is opened.
    /// This is a good place to register custom task runners and plugins.
    /// A library adds its model types with an <see cref="IDatamodelInitializer"/> service instead, which runs after this.
    /// </summary>
    public Action<Datamodel, NodeStoreContainerSettingsBase>? OnDatamodelInit { get; set; }
    /// <summary>
    /// Whether the application's own models are added to every datamodel with no call: the types of the application's
    /// assembly in a namespace with the parts <c>Relatude.Models</c> or <c>Models.Relatude</c>, as
    /// <c>MySite.Relatude.Models</c> (<see cref="DatamodelExtensions.IsModelNamespace"/>), before
    /// <see cref="OnDatamodelInit"/>. On unless turned off. Models elsewhere, and those of a class library, are added in
    /// <see cref="OnDatamodelInit"/> (<c>dm.AddNamespace&lt;T&gt;()</c>, <c>dm.AddModelsByConvention(assembly)</c>).
    /// </summary>
    public bool ModelsByConvention { get; set; } = true;
    /// <summary>
    /// Callback that is triggered when a new database is initialized. 
    /// This is called every time a database is initialized, and before it it opened.
    /// This is a good place to register custom task runners and plugins.
    /// </summary>
    public Action<NodeStore>? OnStoreInit { get; set; }
    /// <summary>
    /// Gets or sets the callback to invoke when the database is closed.
    /// </summary>
    public Action<NodeStore>? OnStoreClose { get; set; }
    /// <summary>
    /// Gets or sets the callback that is invoked when the database is opened.
    /// </summary>
    public Action<NodeStore>? OnStoreOpen { get; set; }

    /// <summary>
    /// Gets or sets the callback that is invoked when the database is opened, but in a background thread.
    /// A library hooks in with an <see cref="IStoreOpenHandler"/> service instead.
    /// </summary>
    public Action<NodeStore>? OnStoreOpenBackground { get; set; }

    /// <summary>
    /// The settings the application registers for itself, each set edited on a tab of its own in the admin
    /// UI beside the server and database settings, layered like those, and read as
    /// <c>db.Settings.Get&lt;T&gt;()</c>; see <see cref="ICustomSettingsDefinition"/>. Add to it with
    /// <see cref="AddCustomSettings"/>. Definitions registered as <see cref="ICustomSettingsDefinition"/>
    /// services are added to these when the server starts - the way a library registers its own.
    /// </summary>
    public List<ICustomSettingsDefinition> CustomSettings { get; } = [];
    /// <summary>Registers a set of custom settings; see <see cref="CustomSettings"/>.</summary>
    public ServerOptions AddCustomSettings(ICustomSettingsDefinition definition) {
        CustomSettings.Add(definition ?? throw new ArgumentNullException(nameof(definition)));
        return this;
    }
    /// <summary>Registers a set of custom settings by the type of its definition; see <see cref="CustomSettings"/>.</summary>
    public ServerOptions AddCustomSettings<TDefinition>() where TDefinition : ICustomSettingsDefinition, new() => AddCustomSettings(new TDefinition());

    /// <summary>
    /// Custom storage for server settings.
    /// If not set, settings will be stored in Relatude.Settings/relatude.db.json below the root data folder
    /// (a relatude.db.json older versions kept in the root data folder itself is moved there at start).
    /// </summary>
    public ISettingsLoader? SettingsLoader { get; set; } = null;
    /// <summary>
    /// Name of the configuration section that is merged over the loaded settings, giving appsettings.json,
    /// appsettings.{Environment}.json, environment variables and user secrets the last word.
    /// The section has the same shape as relatude.db.json. Overridden values are never written back to the
    /// settings file. Set to null to disable. Defaults to "RelatudeDB".
    /// </summary>
    public string? ConfigurationSectionName { get; set; } = SettingsOverlay.DefaultSectionName;
    /// <summary>
    /// Keeps the settings changed in the admin UI apart from relatude.db.json, in relatude.db.overrides.json.
    /// At every start that file is merged over relatude.db.json, and the configuration section over both;
    /// the admin UI writes only there, so relatude.db.json stays as the application deployed it, and
    /// anything in the file can be moved into it from the settings page. On by default. Turned off, the
    /// admin UI writes relatude.db.json, as it did before the file existed.
    /// </summary>
    public bool UseSettingsOverridesFile { get; set; } = true;
    /// <summary>
    /// A file on disk to keep relatude.db.overrides.json in, relative to the root data folder or absolute.
    /// Left null - the default - the file is kept with the default database, at the root of the storage
    /// it keeps its files in (beside its data/, state/ and log/ folders on local disk, in its container
    /// on blob storage), as relatude.db.json and the configuration section describe that database.
    /// </summary>
    public string? SettingsOverridesFilePath { get; set; } = null;
    /// <summary>
    /// Default relative or absolute path to default data folder
    /// </summary>
    public string? DefaultDataFolderPath { get; set; } = null;
    /// <summary>
    /// Default relative or absolute path to temporary folder, used for uploads etc.
    /// </summary>
    public string? DefaultTempFolderPath { get; set; } = null;
    public List<IFileConverter> FileConverters { get; set; } = [];

    /// <summary>
    /// Factory for the url manager of each store container. A url manager owns the mapping between
    /// public page URLs and nodes (addresses become local segments, domains map hosts to trees, and
    /// HTML/Markdown links are stored as rename-proof id tokens). Return null for the classic
    /// behavior where the address is the complete, globally unique URL path.
    /// </summary>
    public Func<NodeStoreContainerSettingsBase, IUrlManager?>? CreateUrlManager { get; set; }

    /// <summary>
    /// How long the server waits, in total, for the databases to close when the host stops. Half of
    /// it is the most it will wait for a database that is still opening; the rest is for the closing
    /// itself, which runs in parallel across the databases. When it runs out the remaining databases
    /// are left to the log replay on the next start - no data is lost, the next start is just slower.
    /// <para>This is not the only budget involved: the host has its own (<c>HostOptions.ShutdownTimeout</c>,
    /// 30 seconds by default) and the container runtime has its own on top of that (Docker sends
    /// SIGKILL 10 seconds after SIGTERM unless <c>--stop-timeout</c> says otherwise). Raising this one
    /// alone achieves nothing - raise them together. Defaults to 25 seconds, just inside the host default.</para>
    /// </summary>
    public TimeSpan ShutdownTimeout { get; set; } = DefaultShutdownTimeout;
    public static TimeSpan DefaultShutdownTimeout => TimeSpan.FromSeconds(25);

    /// <summary>
    /// Which restarts the admin UI may trigger. Both kinds are behind the admin authentication, so both
    /// are allowed by default. Set it to <see cref="RestartOptions.Soft"/> to hide the button that stops
    /// the process - worth doing on a host where nothing would start it again - or to
    /// <see cref="RestartOptions.None"/> to take restarting out of the UI altogether.
    /// </summary>
    public RestartOptions AllowedRestarts { get; set; } = RestartOptions.All;

    /// <summary>
    /// How long a database that auto-opens keeps waiting when the open fails because another process
    /// is still holding its files, before giving up and recording a start-up exception.
    /// <para>This is the outer safety net for a host that starts the new process before the old one has
    /// finished stopping - Azure App Service does exactly that unless
    /// <c>WEBSITE_DISABLE_OVERLAPPED_RECYCLE=1</c> is set. The individual file opens already wait on
    /// their own, so this only matters when a whole attempt failed. Set it to
    /// <see cref="TimeSpan.Zero"/> for a single attempt, as before this existed.</para>
    /// </summary>
    public TimeSpan AutoOpenRetryTimeout { get; set; } = DefaultAutoOpenRetryTimeout;
    public static TimeSpan DefaultAutoOpenRetryTimeout => TimeSpan.FromSeconds(120);

    public TimeSpan AutoRecoveryDelay { get; set; } = DefaultAutoRecoveryDelay;
    public static TimeSpan DefaultAutoRecoveryDelay => TimeSpan.FromMinutes(1);
    public int AutoRecoveryIncidentsPerDay { get; set; } = DefaultAutoRecoveryIncidentsPerDay;
    public static int DefaultAutoRecoveryIncidentsPerDay => 3;
    /// <summary>
    /// How long auto-recovery keeps opening a database again, every <see cref="AutoRecoveryDelay"/>, once
    /// its other steps are used up and the only thing still wrong is a file another process holds. A lock
    /// clears when its holder stops, and a restart of this process cannot make another one stop, so
    /// trying again is the one thing that helps. Logged once an hour while it lasts. Zero gives up after
    /// the last step, as before this existed. Defaults to 24 hours.
    /// </summary>
    public TimeSpan AutoRecoveryLockWait { get; set; } = DefaultAutoRecoveryLockWait;
    public static TimeSpan DefaultAutoRecoveryLockWait => TimeSpan.FromHours(24);
    /// <summary>
    /// How long a host shutdown lets the application requests that are still running finish before it
    /// closes the databases. The databases are closed as soon as they are done, or this runs out,
    /// without waiting for the host's own drain to end (<c>ApplicationStopped</c>): a long request can
    /// hold that up, and a host that ends the process early never gets there, so the files would stay
    /// held for as long as the old process lives. Defaults to 3 seconds.
    /// </summary>
    public TimeSpan ShutdownDrainTimeout { get; set; } = DefaultShutdownDrainTimeout;
    public static TimeSpan DefaultShutdownDrainTimeout => TimeSpan.FromSeconds(3);
}
