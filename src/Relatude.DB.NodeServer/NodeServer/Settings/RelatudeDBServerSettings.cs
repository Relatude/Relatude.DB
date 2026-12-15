using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;

namespace Relatude.DB.NodeServer.Settings;
public class RelatudeDBServerSettings {

    public Guid Id { get; set; } = SecureGuid.New(); // Unique server ID, used for multiple server scenarios
    
    // STATIC SETTINGS (set at startup):
    // Required settings, stored securely in appsettings or environment variables

    public string? MasterUserName { get; set; }
    public string? MasterPassword { get; set; }
    public string? TokenEncryptionSecret { get; set; } // No default, should be unique and secret for each installation
    public bool AllowMasterLoginOutsideLocalhost { get; set; } = false;
    /// <summary>Skips the login entirely for a request that really came from a browser on this
    /// machine. What counts as "this machine" is decided narrowly, and deliberately so: see
    /// <see cref="LocalRequest.IsLocalhost"/>. A loopback peer alone is not enough, because any
    /// reverse proxy in front of the server makes every request arrive from loopback.</summary>
    public bool NoLoginRequiredForLocalhost { get; set; } = true;
    public int TokenCookieMaxAgeInSec { get; set; } = 60 * 60 * 24 * 10; // 10 days

    // Relatude.License: the license this installation runs under, and whether its users may sign in here with it.
    /// <summary>The license key from the Relatude.License portal: the license's id. Optional: the license
    /// server tells it from <see cref="ApiKey"/>, and the Relatude Services page saves it beside the API key. When the
    /// two disagree, the API key's license is the one used; see <see cref="LicenseLogin"/>.</summary>
    public string? LicenseKey { get; set; }
    /// <summary>An API key issued for a license in the portal: all an installation needs to report in and
    /// use the Relatude services, since the license server knows which license it belongs to. It lets
    /// whoever holds it act as this installation towards the license server, so keep it in configuration
    /// or user secrets rather than here.</summary>
    public string? ApiKey { get; set; }
    /// <summary>Offers "Sign in with Relatude.License" on the login page. Who gets in is the license
    /// server's decision: anyone with access to the license there, and only on the license's sign-in
    /// addresses, which are listed on its page there, and on localhost. The master login stays as the
    /// fallback. See <see cref="LicenseLogin"/>.</summary>
    public bool AllowLicenseeAdminLogin { get; set; } = false;
    /// <summary>
    /// Stops this installation reporting in to the license server. Written as the exception rather
    /// than the rule so that the reporting an installation has always done is what an absent
    /// setting means: false, the default, keeps it. What one report carries, and what is lost by
    /// turning it off, is on the setting in the admin UI (<c>SettingsCatalog</c>) and in
    /// <see cref="LicenseLogin.StartHeartbeat"/>.
    /// <para>Read at each beat, so switching it on stops the next one without a restart.</para>
    /// </summary>
    public bool DisableHeartbeat { get; set; }
    /// <summary>
    /// Keeps the anonymous usage counts out of the heartbeat. Unless this is set, the heartbeat carries counts of how
    /// the installation is used and beats every minute rather than every ten: requests, page views, CPU, memory, the
    /// log, sign-in counts, and from the CMS its users and what they open (<see cref="Usage.UsageMeter"/>). Only
    /// whole-number counts: no text, content or names. Read at each beat.
    /// </summary>
    public bool DoNotShareUsageCounts { get; set; }
    /// <summary>Where the Relatude.License server is. Only a self-hosted or test server needs this changed.</summary>
    public string ServicesServerUrl { get; set; } = Defaults.ServicesServerUrl;

    public string? DBAdminUIUrlPath { get; set; }
    /// <summary>
    /// Where this server serves what its pages need of the Relatude IP lookup service: the bot check
    /// (bot.js and BotD) and the route its reports go to, which the server passes on to the service
    /// (<see cref="InfoEndpoint"/>). Null or empty is <c>/-info/</c>. Read at every request, so a change
    /// applies at once - to the tags made after it.
    /// </summary>
    public string? InfoUrlPath { get; set; }
    public string? DBSettingsFilePath { get; set; }

    // Optional  settings, defaults ok for most scenarios
    public bool TokenLockedToIP { get; set; } = false;
    public bool TokenCookieSecure { get; set; } = true;
    public bool TokenCookieSameSite { get; set; } = true;


    // DYNAMIC SETTINGS (can be changed at runtime):

    // Server settings
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string TokenCookieName { get; set; } = "RelatudeDBToken";
    public Guid DefaultStoreId { get; set; }
    public bool AutoRecovery { get; set; } = true;
    public bool AutoRecoveryRestartsProcess { get; set; } = false;
    /// <summary>A process that finds a database held by another asks it to let go, and a process asked so closes the
    /// database: the newest process is the one that has it. Off neither asks nor answers. Read each time.</summary>
    public bool HandOverToNewerProcess { get; set; } = true;
    /// <summary>ASP.NET's error page, with the exception and its stack, for any request in the application that fails -
    /// to every visitor, so only while finding a fault. Read on each request.</summary>
    public bool ShowErrorsInBrowser { get; set; } = false;

    // Each database container settings
    public NodeStoreContainerSettings[]? ContainerSettings { get; set; }

    public static RelatudeDBServerSettings CreateDefault() {
        var io = new IOSettings() {
            Id = Guid.NewGuid(),
            Name = "Local disk",
            Path = Defaults.DataFolderPath,
            IOType = IOTypes.LocalDisk,
        };
        var files = FileStoreSettings.CreateMultiFile(io.Id);
        var local = SettingsLocal.CreateWithNativeEngines();
        local.DefaultFileStore = files.Id;
        var c = new NodeStoreContainerSettings() {
            Id = Guid.NewGuid(),
            Name = "MyDatabase",
            AutoOpen = true,
            LocalSettings = local,
            IOSettings = [io],
            IoDatabase = io.Id,
            FileStoreSettings = [files],
            IoBackup = io.Id,
            IoLog = io.Id,
            DatamodelSources = [new ()
            {
                Id = Guid.NewGuid(),
                Name = "Demo",
                Type = DatamodelSourceType.CompiledTypes,
                Namespace = "Relatude.DB.Demo.Models",
                Reference = "Relatude.DB.NodeStore",
            }
            ],
        };
        return new RelatudeDBServerSettings() {
            Name = "Relatude.DB Server",
            ContainerSettings = [c],
            DefaultStoreId = c.Id,
        };
    }
}

