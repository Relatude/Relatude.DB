using Relatude.DB.AI;
using Relatude.DB.DataStores;
using Relatude.DB.Datamodels;
using Relatude.DB.Email;
using Relatude.DB.FileToText;
using Relatude.DB.Imaging;
using Relatude.DB.IPLookup;
using Relatude.DB.SMS;
using Relatude.DB.Voice;
using Relatude.DB.Translation;

namespace Relatude.DB.NodeServer.Settings;

/// <summary>When a changed setting starts to matter.</summary>
public enum SettingApplies {
    /// <summary>Read every time it is used, so a save is enough.</summary>
    Live,
    /// <summary>Read while the database opens: it takes a close and open to apply.</summary>
    Reopen,
    /// <summary>Read while the host starts: it takes a process restart to apply.</summary>
    Restart,
}

/// <summary>
/// One editable setting. <see cref="Path"/> is the property path into the settings object the group
/// belongs to (<see cref="RelatudeDBServerSettings"/> for the server groups,
/// <see cref="NodeStoreContainerSettings"/> for the database groups), so the editor type, the enum
/// members and the default value are all read off the property itself - only what reflection cannot
/// know is written here.
/// </summary>
public sealed class SettingDefinition {
    public required string Path { get; init; }
    public required string Label { get; init; }
    /// <summary>The inline explanation shown under the field. What the setting does, and what
    /// choosing the other value costs - not a restatement of the label.</summary>
    public required string Help { get; init; }
    public SettingApplies Applies { get; init; } = SettingApplies.Reopen;
    /// <summary>Hides the field unless a sibling holds one of the given values. Inside a
    /// <see cref="SettingListDefinition"/> the sibling is another field of the same element, by its
    /// relative path; in a group it is another setting of the group, by its full path.</summary>
    public SettingVisibility? VisibleWhen { get; init; }
    /// <summary>The other way round: hides the field while a sibling holds one of the given values, for
    /// a field every kind uses but one - a service URL the built-in provider does not need. Siblings
    /// are named as for <see cref="VisibleWhen"/>, and a field with both shows only when both allow it.</summary>
    public SettingVisibility? HiddenWhen { get; init; }
    /// <summary>Fills the field from a runtime list instead of free text: "databases",
    /// "ioProviders", "fileStores" or "cultures". See <c>UISettings.buildPickers</c>.</summary>
    public string? Picker { get; init; }
    /// <summary>Only with <see cref="Picker"/>: the list is what is on offer rather than what is
    /// legal, so the field stays free text with the list one click away - the editor a
    /// <see cref="Suggestions"/> setting gets, but filled at runtime. For a setting whose known
    /// values depend on what is configured (the models an AI service publishes) while any other
    /// value still saves. A picker without this is a closed drop-down, and an empty one leaves an
    /// ordinary text field, which is what a provider with no published list should look like.</summary>
    public bool AllowCustom { get; init; }
    /// <summary>Only with <see cref="Picker"/>: the list applies only while a sibling holds one of the
    /// given values, and the field is plain text otherwise - the models the Relatude AI service
    /// publishes mean nothing to any other provider. Siblings are named as for <see cref="VisibleWhen"/>.</summary>
    public SettingVisibility? PickerWhen { get; init; }
    /// <summary>Enum members not offered as choices, for values the settings file may not hold - the
    /// datamodel source type <c>Code</c>, which only model types added from code carry. A value already
    /// stored is still shown, so an excluded one is visible rather than silently replaced.</summary>
    public string[]? ExcludedChoices { get; init; }
    /// <summary>The values a free text setting usually holds, for one that names a few known things -
    /// an AI provider - but stays open. They are offered beside the field and nothing more: the editor
    /// is still a text field, so a value not listed here saves exactly as a listed one does. A setting
    /// whose values really are closed belongs on an enum, which becomes a drop-down without any of
    /// this. Only meaningful on a text setting; an enum's members come from the type.</summary>
    public SettingSuggestion[]? Suggestions { get; init; }
    /// <summary>Shown after the input, e.g. "GB", "minutes".</summary>
    public string? Unit { get; init; }
    /// <summary>Overrides the editor the property's type asks for, where the type does not say
    /// everything - a string holding a colour. Only <see cref="SettingEditor.Color"/> so far; leave it
    /// unset and the editor follows the type, which is what nearly every setting wants.</summary>
    public SettingEditor? Editor { get; init; }
    /// <summary>Offers a button that fills the field with a freshly made value, for a setting whose
    /// value should be random rather than chosen - a signing key, a token secret. The one kind so far
    /// is <see cref="SettingGenerators.Guid"/>. The button only fills the field; saving is still a
    /// separate step, so a slip is undone like any other edit. Only meaningful on a text setting.</summary>
    public string? Generate { get; init; }
    /// <summary>Never sent to the browser in clear text, and only written when a new value is typed.</summary>
    public bool Secret { get; init; }
    /// <summary>Shown in clear on the page, but still a secret outside it: a signing key. The settings pages
    /// warn while relatude.db.json holds one, as they do for every <see cref="Secret"/>
    /// (see <see cref="SettingsSecrets"/>).</summary>
    public bool Sensitive { get; init; }
    /// <summary>Shown, but not editable from here.</summary>
    public bool ReadOnly { get; init; }
    /// <summary>Said beside the setting while its value comes from relatude.db.overrides.json, this
    /// installation's own file, for a setting every installation should agree on - one the files deployed
    /// with the application are found by, like the short name.</summary>
    public string? InOverridesWarning { get; init; }
    /// <summary>The setting usually belongs to one computer or installation - a memory budget, a folder - so a
    /// change made to it in the admin UI is marked as one that stays here: it is not saved to the project along
    /// with the rest. It still can be, one by one.</summary>
    public bool StaysHere { get; init; }
    public string? Placeholder { get; init; }
    /// <summary>A page worth reading before choosing, shown as a link under the help text. For a
    /// setting whose choice deserves more than the sentence there is room for here.</summary>
    public SettingLink? Link { get; init; }
    /// <summary>Asked in a dialog when the field is changed to <see cref="SettingConfirmation.Value"/>
    /// from a saved value that is anything else, for a choice whose cost is not visible from the field -
    /// turning on the secondary log copies the whole log at the next open. Cancelling leaves the field
    /// as it was.</summary>
    public SettingConfirmation? Confirm { get; init; }
}

/// <summary>What <see cref="SettingDefinition.Confirm"/> asks: a title, what will happen, and optionally
/// the steps of another way to do it, shown as a numbered list with a caution under it.</summary>
public sealed class SettingConfirmation {
    /// <summary>The value that asks, compared as <see cref="SettingVisibility.Values"/> are: "true" for a boolean.</summary>
    public required string Value { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    /// <summary>Said above <see cref="Steps"/>.</summary>
    public string? StepsIntro { get; init; }
    public string[]? Steps { get; init; }
    /// <summary>Said under the steps: what goes wrong when one is done differently.</summary>
    public string? Note { get; init; }
    public required string ConfirmLabel { get; init; }
}

/// <summary>Somewhere to read more about a setting, opened in a new tab from under its help text.</summary>
public sealed class SettingLink {
    public required string Url { get; init; }
    /// <summary>What the link says. A few words on what is on the other side, never "click here".</summary>
    public required string Text { get; init; }
}

/// <summary>The kinds of value the settings page can make up on the spot, see <see cref="SettingDefinition.Generate"/>.</summary>
public static class SettingGenerators {
    /// <summary>A new random guid, written in its usual dashed form.</summary>
    public const string Guid = "guid";
    /// <summary>32 random bytes in base64: a key for AES-256, a pepper.</summary>
    public const string Key = "key";
}

/// <summary>
/// The runtime lists a <see cref="SettingDefinition.Picker"/> can name that are not built with the
/// page. The lists that are - the databases, the storage providers, the file stores, the cultures,
/// the index engines - are named where they are filled, in <c>UISettings</c>, and read straight off
/// the settings object beside them. These two are fetched from an AI service instead, on their own
/// command and only when a provider that publishes them is chosen, so the name is written in two
/// places and is a constant rather than a literal in each.
/// </summary>
public static class SettingPickers {
    /// <summary>Embedding model names, from the configured AI service. Empty for a provider that publishes none.</summary>
    public const string AiEmbeddingModels = "aiEmbeddingModels";
    /// <summary>Completion model names, from the configured AI service. Empty for a provider that publishes none.</summary>
    public const string AiCompletionModels = "aiCompletionModels";
}

/// <summary>One of the values a free text setting offers. <see cref="Hint"/> is a few words shown
/// beside it - what picking it needs or costs - for a reader choosing between them.</summary>
public sealed class SettingSuggestion {
    public required string Value { get; init; }
    public string? Hint { get; init; }
}

/// <summary>A condition on a sibling field, which holds while the sibling has one of these values:
/// <see cref="SettingDefinition.VisibleWhen"/> shows a field only then, <see cref="SettingDefinition.HiddenWhen"/>
/// hides it then. So an element, or a group, only shows the settings its own type actually uses.</summary>
public sealed class SettingVisibility {
    /// <summary>The sibling field, by the same path the fields use: relative inside a list, full in a group.</summary>
    public required string Path { get; init; }
    /// <summary>The sibling's values the condition holds for: enum member names, "true"/"false" for a
    /// boolean sibling, or the names a text sibling may hold, where "" also stands for no value. They
    /// are compared without regard to case or surrounding spaces.</summary>
    public required string[] Values { get; init; }
    /// <summary>A further condition that must hold as well, for a field that depends on two siblings (a text file source's format only matters for text files).</summary>
    public SettingVisibility? And { get; init; }
}

/// <summary>
/// Turns a group into an editor for a collection: the elements of <see cref="Path"/> are listed, each
/// showing <see cref="Fields"/>, and elements can be added and removed. Field paths are relative to
/// one element; the server turns them into full paths ("IOSettings[8f1c...].Path"), so an element's
/// fields save, mark defaults and report configuration overrides exactly like any other setting.
///
/// A field path may appear more than once as long as the <see cref="SettingDefinition.VisibleWhen"/>
/// values of the copies do not overlap, so one property that means different things to different
/// kinds of element - what a datamodel source's Reference names - can be labelled and explained as
/// the kind at hand rather than as all of them at once. At most one copy is ever visible.
/// </summary>
public sealed class SettingListDefinition {
    /// <summary>The collection property on the settings object, e.g. "IOSettings".</summary>
    public required string Path { get; init; }
    /// <summary>What one element is called, used in the add button and in messages: "storage provider".</summary>
    public required string ItemName { get; init; }
    /// <summary>The field whose value names an element in the list header.</summary>
    public required string LabelField { get; init; }
    /// <summary>Shown under the list when it is empty.</summary>
    public required string EmptyHelp { get; init; }
    /// <summary>What a newly added element starts as, by field path. Values are written through the
    /// same conversion as any edit, so enums are named and numbers may be strings. Without this a new
    /// element holds its type's zero values, which for an enum is whatever happens to be first - not
    /// a choice anyone made.</summary>
    public Dictionary<string, string>? NewItem { get; init; }
    public required SettingDefinition[] Fields { get; init; }
    /// <summary>Elements added or removed on an installation usually belong to it, as
    /// <see cref="SettingDefinition.StaysHere"/> says of a setting.</summary>
    public bool StaysHere { get; init; }
}

public sealed class SettingGroupDefinition {
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>Explains the group as a whole, above its fields.</summary>
    public string? Help { get; init; }
    public SettingDefinition[] Settings { get; init; } = [];
    /// <summary>When set, the group edits a collection rather than a fixed set of settings.</summary>
    public SettingListDefinition? List { get; init; }
}

/// <summary>
/// A top level entry in the settings navigation, holding the groups that belong together. Sections
/// exist for the reader, not for the settings: nothing resolves through one, so regrouping is free.
/// </summary>
public sealed class SettingSectionDefinition {
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>A name the admin UI maps to a glyph, so the choice of icon set stays in the UI.
    /// An unknown name falls back to a neutral icon rather than to nothing.</summary>
    public required string Icon { get; init; }
    public required SettingGroupDefinition[] Groups { get; init; }
}

/// <summary>
/// What the settings sections of the admin UI show: which settings are editable, how they are
/// grouped into sections and groups for the navigation, and what each one does. The value, the
/// default, the editor and the enum members are derived from the settings classes themselves (see
/// <see cref="SettingsAccessor"/>), so this file only carries what the types cannot say. A settings property that is missing here is simply not
/// editable from the UI - <c>SettingsCatalogTests</c> lists those, so new ones are noticed.
/// </summary>
public static class SettingsCatalog {

    /// <summary>
    /// The three index engine lists differ only in which engines they offer and how the memory budget
    /// reads for those, so one shape serves all of them. Fields are the three properties of
    /// <see cref="IndexEngineSettings"/>: the type name with the built-in engines suggested (the field
    /// stays free text so a custom engine's type name saves too - LateBindingsTests checks every
    /// suggestion is recognised), the memory budget, and the id that the defaults refer to.
    /// </summary>
    static SettingGroupDefinition indexEngineList(string id, string title, string path, string help, string emptyHelp,
        string newItemType, SettingSuggestion[] types, string typeHelp, string memoryHelp, SettingLink? typeLink = null) {
        return new() {
            Id = id,
            Title = title,
            Help = help,
            List = new() {
                Path = path,
                ItemName = "index engine",
                LabelField = "TypeName",
                EmptyHelp = emptyHelp,
                NewItem = new() { ["TypeName"] = newItemType, ["MaxMemoryUsageInMb"] = new IndexEngineSettings().MaxMemoryUsageInMb.ToString() },
                Fields = [
                    new() { Path = "TypeName", Label = "Engine", Suggestions = types, Help = typeHelp, Link = typeLink },
                    new() { Path = "MaxMemoryUsageInMb", Label = "Memory budget", StaysHere = true, Unit = "MB", Help = memoryHelp },
                    new() {
                        Path = "Id", Label = "Engine id", ReadOnly = true,
                        Help = "What the default above refers to, and the name of the engine's folder below the index folder. Generated when the engine is added, and never reused.",
                    },
                ],
            },
        };
    }

    /// <summary>
    /// What the SMS provider type holds when it means the hosted Relatude service: nothing, or one of
    /// the service's two names. The fields only a custom provider uses are hidden for exactly these,
    /// the names <c>LateBindings.CreateSmsProvider</c> builds the service for - SettingsCatalogTests
    /// checks the two stay in step. A method rather than a field, so the order the static members
    /// are initialized in does not matter.
    /// </summary>
    static SettingVisibility relatudeSmsService() => new() {
        Path = "SMSSettings.TypeName",
        Values = ["", RelatudeServicesSMSProvider.ShortName, nameof(RelatudeServicesSMSProvider)],
    };

    /// <summary>
    /// What the e-mail provider type holds when it means the hosted Relatude service, as for SMS: nothing,
    /// or one of the service's two names - the ones <c>LateBindings.CreateEmailProvider</c> builds the
    /// service for. The service URL and API key only a custom provider uses are hidden for exactly these;
    /// SettingsCatalogTests checks the two stay in step.
    /// </summary>
    static SettingVisibility relatudeEmailService() => new() {
        Path = "EmailSettings.TypeName",
        Values = ["", RelatudeServicesEmailProvider.ShortName, nameof(RelatudeServicesEmailProvider)],
    };

    /// <summary>
    /// What the imaging, file-to-text, translation, voice and IP lookup provider types hold when they mean the hosted
    /// Relatude service: nothing, or one of the service's two names - the ones <c>LateBindings.CreateImagingProvider</c>,
    /// <c>CreateFileToTextProvider</c>, <c>CreateTranslationProvider</c>, <c>CreateVoiceProvider</c> and <c>CreateIPLookupProvider</c> build the service for. The API key only a custom provider
    /// uses is hidden for exactly these; SettingsCatalogTests checks the two stay in step.
    /// </summary>
    static SettingVisibility relatudeImagingService() => new() {
        Path = "ImagingSettings.TypeName",
        Values = ["", RelatudeServicesImagingProvider.ShortName, nameof(RelatudeServicesImagingProvider)],
    };
    static SettingVisibility relatudeFileToTextService() => new() {
        Path = "FileToTextSettings.TypeName",
        Values = ["", RelatudeServicesFileToTextProvider.ShortName, nameof(RelatudeServicesFileToTextProvider)],
    };
    static SettingVisibility relatudeTranslationService() => new() {
        Path = "TranslationSettings.TypeName",
        Values = ["", RelatudeServicesTranslationProvider.ShortName, nameof(RelatudeServicesTranslationProvider)],
    };
    static SettingVisibility relatudeVoiceService() => new() {
        Path = "VoiceSettings.TypeName",
        Values = ["", RelatudeServicesVoiceProvider.ShortName, nameof(RelatudeServicesVoiceProvider)],
    };
    static SettingVisibility relatudeIPLookupService() => new() {
        Path = "IPLookupSettings.TypeName",
        Values = ["", RelatudeServicesIPLookupProvider.ShortName, nameof(RelatudeServicesIPLookupProvider)],
    };

    /// <summary>
    /// What the AI provider type holds when it means the hosted Relatude service, by either of its
    /// names - the ones <c>LateBindings.CreateAiProvider</c> builds the service for. Unlike SMS an empty
    /// value is not among them: an empty AI provider type means Azure OpenAI.
    /// </summary>
    static SettingVisibility relatudeAiService() => new() {
        Path = "AISettings.TypeName",
        Values = [RelatudeServicesAIProvider.ShortName, nameof(RelatudeServicesAIProvider)],
    };

    public static SettingSectionDefinition[] Server { get; } = [
        new() {
            Id = "general", Title = "General", Icon = "server",
            Groups = [
                new() {
                    Id = "identity",
                    Title = "Identity",
                    Help = "Names this server and picks the database that answers requests that do not name one.",
                    Settings = [
                        new() {
                            Path = "Name", Label = "Server name", Applies = SettingApplies.Live,
                            Help = "Shown in the admin UI and in log lines. Purely a label - nothing resolves by it.",
                        },
                        new() {
                            Path = "Description", Label = "Description", Applies = SettingApplies.Live,
                            Help = "Free text for whoever opens this admin UI next. Not used by the server.",
                        },
                        new() {
                            Path = "DefaultStoreId", Label = "Default database", Picker = "databases", Applies = SettingApplies.Live,
                            Help = "The database used when application code asks for a store without naming one. Every other database stays reachable by id.",
                        },
                        new() {
                            Path = "Id", Label = "Server id", ReadOnly = true,
                            Help = "Identifies this server when several share storage. Generated once; changing it would make the others treat this server as a new one.",
                        },
                    ],
                },
                new() {
                    Id = "hosting",
                    Title = "Hosting",
                    Help = "Where the admin UI lives, where the bot check is served, and where the settings file is read from. The admin UI path and the settings file are read once, while the routes are mapped.",
                    Settings = [
                        new() {
                            Path = "DBAdminUIUrlPath", Label = "Admin UI path", Applies = SettingApplies.Restart, Placeholder = "/relatude.db",
                            Help = "The URL prefix serving this admin UI and its API. Moving it off the default is mild obscurity, not access control - the login still guards it.",
                        },
                        new() {
                            Path = "InfoUrlPath", Label = "Info path", Applies = SettingApplies.Live, Placeholder = BotCheck.DefaultUrlPath,
                            Help = "Where this server serves what its pages need of the Relatude IP lookup service: the bot check pages carry (bot.js and Fingerprint's BotD) and the route its reports go to, which the server passes on to the service. Browsers never talk to the service itself. Change it if the application has a route of its own there; the bot check tags made after the change point at the new path.",
                        },
                        new() {
                            Path = "DBSettingsFilePath", Label = "Settings file", Applies = SettingApplies.Restart, Placeholder = Defaults.SettingsFilePath,
                            Help = "What these pages name as the file the settings come from. The server reads " + Defaults.SettingsFilePath + " below the data folder, unless the application loads its settings some other way; setting this neither moves that file nor makes the next start read another.",
                        },
                    ],
                },
                new() {
                    Id = "errors",
                    Title = "Errors",
                    Help = "What a visitor sees when a request to the application fails.",
                    Settings = [
                        new() {
                            Path = "ShowErrorsInBrowser", Label = "Show errors in the browser", Applies = SettingApplies.Live,
                            Help = "Shows ASP.NET's error page - the exception, where it was thrown and the request - instead of a bare error, for any request in the application that fails, not only those to this admin UI. Every visitor sees it, so turn it on only while finding a fault. Errors while the application starts are ASP.NET's own to show: set ASPNETCORE_DETAILEDERRORS to true for those.",
                        },
                    ],
                },
                new() {
                    Id = "recovery",
                    Title = "Automatic recovery",
                    Help = "What the server does on its own when a database fails to open on start-up, or goes into a critical error state while open. A minute later it restarts that database; if that does not bring it back, it restarts the whole server a minute after that. One such incident counts once, however many steps it takes, and at most three are attempted per 24 hours in one process. Every attempt and its result, with timings, is written to the database's critical error log.",
                    Settings = [
                        new() {
                            Path = "AutoRecovery", Label = "Recover automatically", Applies = SettingApplies.Live,
                            Help = "Off leaves a database that failed to start, or went into a critical error state, as it is until someone restarts it by hand. A recovery already waiting for its next step stops at that step.",
                        },
                        new() {
                            Path = "AutoRecoveryRestartsProcess", Label = "Restart the process as a last resort", Applies = SettingApplies.Live,
                            Help = "When restarting the whole server did not help either, stops the process a minute later so the host starts a new one, as App Service, IIS and the container platforms do. Never on a host that would not start it again, such as a plain dotnet run. The stops are recorded with the database's logs, so a new process does not stop again once three have been made in 24 hours.",
                        },
                        new() {
                            Path = "HandOverToNewerProcess", Label = "Hand over to a newer process", Applies = SettingApplies.Live,
                            Help = "A process that finds a database held by another process leaves a request beside its log, and the process holding it flushes, closes the database and lets go within a few seconds, so the newest process is the one that has it. That is what a host needs when it starts the new process before it has stopped the old one, as Azure App Service does when it recycles. A process that has just taken a database over refuses for two minutes, so two instances on the same files do not take it from each other in turn. Off neither asks nor answers: the new process waits for the old one to stop. Each handover is described in the critical error log.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "security", Title = "Security", Icon = "security",
            Groups = [
                new() {
                    Id = "master-login",
                    Title = "Master login",
                    Help = "The fallback account for this admin UI. It exists outside any database, so it still works when every database is closed or broken.",
                    Settings = [
                        new() {
                            Path = "MasterUserName", Label = "Master user name", Applies = SettingApplies.Live,
                            Help = "Leave both this and the password empty to disable the master login entirely and rely on database users only.",
                        },
                        new() {
                            Path = "MasterPassword", Label = "Master password", Secret = true, Applies = SettingApplies.Live,
                            Help = "Stored as written. Keep it in appsettings, an environment variable or user secrets rather than in the settings file - values that come from configuration are never written to disk.",
                        },
                        new() {
                            Path = "AllowMasterLoginOutsideLocalhost", Label = "Allow master login remotely", Applies = SettingApplies.Live,
                            Help = "Off means the master account only works from the machine itself, so a leaked master password cannot be used from the internet. Turn it on only when you administer this server remotely.",
                        },
                        new() {
                            Path = "NoLoginRequiredForLocalhost", Label = "Skip login on localhost", Applies = SettingApplies.Live,
                            Help = "Opens the admin UI without a login for browsers on this machine. The check is deliberately narrow, since a reverse proxy makes every request look local - but on a shared machine every local process gets in.",
                        },
                    ],
                },
                new() {
                    Id = "relatude-license",
                    Title = "Relatude Services",
                    Help = "The license this installation runs under, from services.relatude.com. An API key is what lets it use the Relatude services; the license key is looked up from it. With Cloud sign-in on, everyone with access to the license can sign in here with their Relatude account instead of the master password: on localhost, and on the addresses listed under Sign-in addresses on the license's Installations page.",
                    Settings = [
                        new() {
                            Path = "LicenseKey", Label = "License key", Applies = SettingApplies.Live,
                            Help = "The license's id. It need not be set: the license server tells it from the API key, and the Relatude Services page saves it beside the API key. When the two disagree, the API key's license is the one used.",
                        },
                        new() {
                            Path = "ApiKey", Label = "API key", Secret = true, Applies = SettingApplies.Live,
                            Help = "One of the license's API keys, from its page in the portal - the one key to copy. It tells the license server which license this is and identifies this installation to it, so keep it in configuration or user secrets rather than in the settings file. The Relatude Services page checks a pasted key with the license server before saving it.",
                        },
                        new() {
                            Path = "AllowLicenseeAdminLogin", Label = "Cloud sign-in", Applies = SettingApplies.Live,
                            Help = "Shows \"Sign in with Relatude Services\" on the login page. Who gets in is decided by the license server: anyone with access to the license, on localhost and on the addresses listed under Sign-in addresses on the license's Installations page. Turning it off ends those sessions at once; the master login is unaffected either way.",
                        },
                        new() {
                            Path = "DoNotShareUsageCounts", Label = "Do not share anonymous usage counts", Applies = SettingApplies.Live,
                            Help = "Unless this is on, the heartbeat sends Relatude anonymous figures of how this installation is used, every minute: request and page view counts, CPU and memory, node count, the log's size, sign-in counts, and with the CMS how many use it, what they open and how many messages Rela is sent. Only whole-number counts are shared: no text, site content, user names or anything that names a person.",
                        },
                        // Reporting in (DisableHeartbeat) is deliberately not offered here: it stays a
                        // setting in the json file for whoever has a reason to turn it off, but it is
                        // not a switch the admin UI puts in front of everyone.
#if DEBUG
                        // Only a debug build of the server offers the license server address: pointing
                        // an installation at another license server is for developing that server,
                        // not something a production admin UI should invite.
                        new() {
                            Path = "ServicesServerUrl", Label = "License server", Applies = SettingApplies.Live, Placeholder = Defaults.ServicesServerUrl,
                            Help = "Only for a self-hosted or test license server. Everything the sign-in and the reporting send goes there instead.",
                        },
#endif
                    ],
                },
                new() {
                    Id = "tokens",
                    Title = "Session cookie",
                    Help = "How an admin session is carried between requests once someone has logged in.",
                    Settings = [
                        new() {
                            Path = "TokenEncryptionSecret", Label = "Token secret", Secret = true, Applies = SettingApplies.Restart, Generate = SettingGenerators.Guid,
                            Help = "Signs and encrypts session tokens. It has no default: set a long random value, unique per installation, or tokens minted by one server are readable by another. The button makes one. Changing it logs everyone out.",
                        },
                        new() {
                            Path = "TokenCookieName", Label = "Cookie name", Applies = SettingApplies.Live,
                            Help = "Only worth changing when two Relatude.DB servers share one host name and would otherwise overwrite each other's cookie.",
                        },
                        new() {
                            Path = "TokenCookieMaxAgeInSec", Label = "Session lifetime", Unit = "seconds", Applies = SettingApplies.Live,
                            Help = "How long a login lasts before the admin UI asks again. Shorter limits the damage of a stolen cookie; longer is friendlier on a trusted machine.",
                        },
                        new() {
                            Path = "TokenLockedToIP", Label = "Lock token to IP address", Applies = SettingApplies.Live,
                            Help = "Binds a session to the address it was issued to, so a copied cookie is useless elsewhere. It also logs people out whenever their address changes - mobile networks, VPNs, load-balanced clients.",
                        },
                        new() {
                            Path = "TokenCookieSecure", Label = "Secure cookie", Applies = SettingApplies.Live,
                            Help = "Sends the cookie over HTTPS only. Leave it on; turning it off is for plain-HTTP development, and it lets the session travel in clear text.",
                        },
                        new() {
                            Path = "TokenCookieSameSite", Label = "SameSite cookie", Applies = SettingApplies.Live,
                            Help = "Stops the browser from sending the session cookie on requests started by other sites, which is what blocks cross-site request forgery. Turn it off only if the admin UI is embedded in a page on another domain.",
                        },
                    ],
                },
            ],
        },
    ];

    public static SettingSectionDefinition[] Database { get; } = [
        new() {
            Id = "general", Title = "General", Icon = "database",
            Groups = [
                new() {
                    Id = "database",
                    Title = "Database",
                    Help = "Identity of this database and how it behaves while the server starts.",
                    Settings = [
                        new() {
                            Path = "Name", Label = "Name", Applies = SettingApplies.Live,
                            Help = "Shown in the admin UI and used in log lines. Application code addresses the database by id, so renaming is safe.",
                        },
                        new() {
                            Path = "ShortName", Label = "Short name", Applies = SettingApplies.Reopen, Placeholder = "None",
                            Help = "Names this database's folder in " + Defaults.SettingsFolderPath + " - the part of the project's files that is this database's: " + DatabaseShortName.SettingsFolder("{short name}")
                                + "/ holds the definitions of its logs (logs/) and GraphQL endpoints (graphql/) and its model changes (datamodel.json). "
                                + "Without one they are kept directly in " + Defaults.SettingsFolderPath + ", which only one database can do. "
                                + "Letters, digits, '-' and '_', and unique among the databases. A change takes the files along when the database is next opened. "
                                + "Every installation should have the same short name, so give it in " + Defaults.SettingsFileName + ".",
                            InOverridesWarning = "This short name is only this installation's: " + Defaults.SettingsFileName + " does not have it. "
                                + "The project's log and endpoint definitions and model changes are found by the short name, "
                                + "so this installation reads other ones than the rest. Save it to the project, or undo it.",
                        },
                        new() {
                            Path = "Description", Label = "Description", Applies = SettingApplies.Live,
                            Help = "Free text describing what this database holds. Not used by the server.",
                        },
                        new() {
                            Path = "Id", Label = "Database id", ReadOnly = true,
                            Help = "How application code and the settings file address this database. It is part of the stored data's identity, so it cannot be changed here.",
                        },
                        new() {
                            Path = "AutoOpen", Label = "Open on start-up", Applies = SettingApplies.Restart,
                            Help = "Opens the database as the server starts. Off leaves it closed until someone opens it from the admin UI - useful for a database that is large, broken, or only needed occasionally.",
                        },
                        new() {
                            Path = "WaitUntilOpen", Label = "Hold requests until open", Applies = SettingApplies.Restart,
                            Help = "Makes incoming requests wait behind the opening database instead of failing. Replaying a large log can take a while, so the first requests after a start are slow rather than broken.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "datamodel", Title = "Data model", Icon = "model",
            Groups = [
                new() {
                    Id = "datamodel-sources",
                    Title = "Model sources",
                    Help = "Where this database's node types and relations come from. Every source is loaded into one model, "
                        + "in the order listed, so a type is defined by the first source that has it. The model is built while the "
                        + "database opens: a source that has just been added or changed does nothing until the database is closed "
                        + "and opened again. A source added here starts turned off, because an unfinished one would stop the "
                        + "database from opening - fill it in, then turn it on. A source that is filled in but has no types yet "
                        + "is fine: it loads as an empty source, and the data model editor can write the first type into it. "
                        + "Model types registered from application code "
                        + "(OnDatamodelInit) are always loaded and are not listed here.",
                    List = new() {
                        Path = "DatamodelSources",
                        ItemName = "model source",
                        LabelField = "Name",
                        EmptyHelp = "No model source is configured, so this database only has the types application code registers itself. "
                            + "Without either it has no model, and everything stored in it is a bare node.",
                        // an assembly namespace: the code first case, and the only kind needing nothing on disk
                        NewItem = new() { ["Name"] = "New model source", ["Type"] = "CompiledTypes", ["Enabled"] = "false" },
                        Fields = [
                            new() {
                                Path = "Name", Label = "Name",
                                Help = "What this source is called here and in the error message when it fails to load. A label only - the model refers to it by id.",
                            },
                            new() {
                                Path = "Enabled", Label = "Enable",
                                Help = "Off skips the source entirely: its types leave the model at the next open, and nodes stored under them come back without the properties those types declared. It is how a source is taken out of the model without losing what it says.",
                            },
                            new() {
                                Path = "Type", Label = "Kind", ExcludedChoices = ["Code"],
                                Help = "Where the types are read from. Compiled types are classes compiled into the application: an assembly and the namespace holding the model classes. Runtime types are model files on disk, read when the database opens, so the model can change without rebuilding - each type in one still needs a plain backing class in the application for queries to map onto.",
                            },
                            new() {
                                Path = "Reference", Label = "Assembly", Placeholder = "Current project",
                                VisibleWhen = new() { Path = "Type", Values = ["CompiledTypes"] },
                                Help = "The assembly holding the model classes, by name and without \".dll\". Empty is the current project: the assembly the application runs as. The assembly has to be referenced by, or copied next to, the application - naming one that is not there fails when the database opens. The data model editor can scan the running application for the assemblies it can see.",
                            },
                            new() {
                                Path = "Namespace", Label = "Namespace", Placeholder = "MyApp.Models",
                                VisibleWhen = new() { Path = "Type", Values = ["CompiledTypes"] },
                                Help = "The namespace the model classes live in. Required. One namespace, or a pattern where * stands for any run of characters: \"MyApp.Models.*\" takes MyApp.Models and every namespace under it, \"MyApp.*.Models\" takes MyApp.Web.Models and MyApp.Api.Models. A namespace that holds no model types is loaded as an empty source, so a source can be configured before its first type exists - the database opens and notes it in the log, which is also where a typo shows up.",
                            },
                            new() {
                                Path = "GenerateModelFile", Label = "Generate source code",
                                VisibleWhen = new() { Path = "Type", Values = ["CompiledTypes"] },
                                Help = "Lets the data model editor write the model as C# files into a folder of the project, named below. When a model is activated, every file in that folder is deleted and one file per node type and relation is generated in its place, each starting with a comment saying it is generated and will be overwritten. Files in the folder without that comment are listed before the activation, which goes ahead only when they are given up. The application then has to be rebuilt and restarted before the change takes effect. Off, the source is shown read only in the editor.",
                            },
                            new() {
                                Path = "SourceCodePath", Label = "Source code folder", Placeholder = "Relatude.Models",
                                VisibleWhen = new() { Path = "GenerateModelFile", Values = ["true"], And = new() { Path = "Type", Values = ["CompiledTypes"] } },
                                Help = "The folder the generated C# files go into, relative to the application's folder unless rooted. It has to be inside the project that builds the assembly above, so the generated classes are compiled into it.",
                            },
                            new() {
                                Path = "Filepath", Label = "Model file or folder", Placeholder = DatamodelSourceLoader.DefaultRuntimeTypesFolder + "/{name}",
                                VisibleWhen = new() { Path = "Type", Values = ["RuntimeTypes"] },
                                Help = "A .json model file, or a folder whose .json files are all loaded. Relative paths resolve against the application's folder. Empty gives the source a folder of its own named after it, \"" + DatamodelSourceLoader.DefaultRuntimeTypesFolder + "/{name}\", beside the default database's files; renaming such a source here or in the data model editor writes its current folder in, so its files are not left behind. A folder that is empty, or not there yet, loads as an empty source and is created when the data model editor writes the first type into it. Ignored when a storage provider is named below.",
                            },
                            new() {
                                Path = "FileIO", Label = "Read through provider", Picker = "ioProviders",
                                VisibleWhen = new() { Path = "Type", Values = ["RuntimeTypes"] },
                                Help = "Reads the model from one of the storage providers instead of from the file system, which is how a model kept in blob storage is loaded. Setting it takes over from the path above and makes the file name below the one that is read.",
                            },
                            new() {
                                Path = "Reference", Label = "File name",
                                VisibleWhen = new() { Path = "Type", Values = ["RuntimeTypes"] },
                                Help = "The model file to read from the storage provider above. Only used when a provider is set - the path above is what names the file otherwise.",
                            },
                            new() {
                                Path = "Color", Label = "Colour", Editor = SettingEditor.Color, Applies = SettingApplies.Live,
                                Help = "The colour the admin UI marks this source's types and relations with, wherever they are listed: the data model editor, the dashboard's content panel, the query page's type picker. Any CSS colour, and empty takes one from a palette by the source's position in the list - which is what every source did before there was anything to set here.",
                            },
                            new() {
                                Path = "Id", Label = "Source id", ReadOnly = true,
                                Help = "Stamped on every node type and relation this source adds, which is how the model knows what came from where. Generated when the source is added.",
                            },
                        ],
                    },
                },
            ],
        },
        new() {
            Id = "storage", Title = "Storage", Icon = "storage",
            Groups = [
                new() {
                    Id = "providers",
                    Title = "IO providers",
                    Help = "The places this database may keep files. An IO provider is only a place; what actually goes there is decided by the IO assignments and the FileValue providers below. IO providers are defined per database, but their ids are resolved across the whole server, so one that another database points at cannot be removed here.",
                    List = new() {
                        Path = "IOSettings",
                        ItemName = "IO provider",
                        LabelField = "Name",
                        EmptyHelp = "This database has nowhere to put anything. Add an IO provider, then point the IO assignments below at it.",
                        // local disk, because a new provider that quietly threw everything away would
                        // be the worst of the three to land on by accident
                        NewItem = new() { ["Name"] = "New provider", ["IOType"] = "LocalDisk" },
                        Fields = [
                            new() {
                                Path = "Name", Label = "Name",
                                Help = "What this IO provider is called in the IO assignments below and in the Files and Storage sections. A location, usually: \"Local disk\", \"Archive blob container\".",
                            },
                            new() {
                                Path = "IOType", Label = "Type",
                                Help = "Local disk keeps files in a folder under the application. Azure Blob Storage keeps them in a container, which is what survives a redeployed container image. Memory keeps nothing: everything written to it is gone when the process stops, which is what makes it right for tests and wrong for anything else.",
                            },
                            new() {
                                Path = "Path", Label = "Folder", StaysHere = true, Placeholder = "~/relatude.db",
                                VisibleWhen = new() { Path = "IOType", Values = ["LocalDisk"] },
                                Help = "The folder on disk, relative to the application root unless it is rooted. It has to stay under the application root - a path that escapes it is refused when the provider is created, not when it is saved.",
                            },
                            new() {
                                Path = "BlobConnectionString", Label = "Connection string", StaysHere = true, Secret = true,
                                VisibleWhen = new() { Path = "IOType", Values = ["AzureBlobStorage"] },
                                Help = "The storage account connection string. Keep it in appsettings, an environment variable or user secrets rather than in the settings file - values that come from configuration are never written to disk.",
                            },
                            new() {
                                Path = "BlobContainerName", Label = "Container", StaysHere = true,
                                VisibleWhen = new() { Path = "IOType", Values = ["AzureBlobStorage"] },
                                Help = "The blob container these files live in. It is created if it does not exist.",
                            },
                            new() {
                                Path = "LockBlob", Label = "Lock the container",
                                VisibleWhen = new() { Path = "IOType", Values = ["AzureBlobStorage"] },
                                Help = "Locks the container while this instance writes it, so a second instance cannot write the same database and corrupt it; reads take no lock. The lock is a 15-second lease on a blob named _lock, renewed every 5 seconds, so one left behind by an instance that stopped without letting go holds the next start back for up to 15 seconds - a write waits up to 20 for it. Leases older versions left on single blobs block writes to them: break them under Files, on this storage, with Leases.",
                            },
                            new() {
                                Path = "Id", Label = "IO provider id", ReadOnly = true,
                                Help = "How the IO assignments, the FileValue providers and the settings file refer to this IO provider. Generated when it is added.",
                            },
                        ],
                    },
                },
                new() {
                    Id = "storage",
                    Title = "IO assignments",
                    Help = "Which of the IO providers above each kind of file goes to. Changing an assignment does not move anything: the files already written stay where they are, and only what is written from then on goes to the new IO provider.",
                    Settings = [
                        new() {
                            Path = "IoDatabase", Label = "Database files", Picker = "ioProviders",
                            Help = "Holds the transaction log and the state snapshots - the database itself. Every other assignment falls back to this one when left empty.",
                        },
                        new() {
                            Path = "IoDatabaseSecondary", Label = "Secondary log copy", Picker = "ioProviders",
                            Help = "A second provider the transaction log is mirrored to, so the data survives losing the primary storage. Every write goes to both, which costs write latency.",
                        },
                        new() {
                            Path = "IoIndexes", Label = "Index files", Picker = "ioProviders",
                            Help = "Where index snapshots are written. Pointing this at fast local disk while the database lives on network storage is the usual reason to set it - indexes are rebuilt from the log if lost.",
                        },
                        new() {
                            Path = "IoBackup", Label = "Backup files", Picker = "ioProviders",
                            Help = "Where automatic and manual backups are written. A provider on different hardware than the database is what makes a backup worth having.",
                        },
                        new() {
                            Path = "IoLog", Label = "Activity log files", Picker = "ioProviders",
                            Help = "Where the activity log (queries, transactions, errors shown under Logs) is stored. Separate from the transaction log, which is data, not diagnostics.",
                        },
                    ],
                },
                new() {
                    Id = "file-stores",
                    Title = "FileValue providers",
                    Help = "Where uploaded files - the values of file properties - are kept. Each FileValue provider sits on one of the IO providers above and decides how the files are laid out inside it. With none configured the database uses an implicit one on its own IO provider, which is enough for most installations - add FileValue providers here to split files across IO providers, or to move new uploads somewhere else without touching the ones already stored.",
                    List = new() {
                        Path = "FileStoreSettings",
                        ItemName = "FileValue provider",
                        LabelField = "IoProviderId",
                        EmptyHelp = "No FileValue provider is configured, so uploads go to an implicit one on this database's own IO provider.",
                        // the same layout the database would have used on its own; one copy per content
                        // and SHA256 come from the class, which defaults a new store to them
                        NewItem = new() { ["StoreType"] = "MultiFile" },
                        Fields = [
                            new() {
                                Path = "StoreType", Label = "FileValue provider",
                                Help = "MultiFile writes one file per stored file, which is easy to inspect and to back up piecemeal. SingleFile packs everything into one container, which is faster with very many small files and kinder to file-count limits. It is how existing files are read, so changing it on a FileValue provider that holds files makes them unreadable.",
                            },
                            new() {
                                Path = "IoProviderId", Label = "IO provider", Picker = "ioProviders",
                                Help = "Which of the IO providers above holds this FileValue provider's files. Changing it on one that already holds files does not move them - the files stay where they were written and stop resolving.",
                            },
                            new() {
                                Path = "MultiFileFolderDepth", Label = "Folder depth",
                                VisibleWhen = new() { Path = "StoreType", Values = ["MultiFile"] },
                                Help = "How many nested folders the files are spread over. Deeper keeps any single folder small, which matters on file systems that slow down with very many entries in one directory. Empty uses the built-in depth.",
                            },
                            new() {
                                Path = "SameHashSameFile", Label = "Same hash, same file",
                                VisibleWhen = new() { Path = "StoreType", Values = ["MultiFile"] },
                                Help = "Keeps one copy of any content: an upload with the same hash and length as a file already in this FileValue provider points at that file instead of being stored again. Shared files are only deleted by the unreferenced file cleanup, not when a file is removed from a node. Applies to new uploads; files already stored are left as they are, and stay readable if this is turned off again. On blob storage a new file is written twice, as it is copied into place. On for a new FileValue provider; one set up before this option existed has it off.",
                            },
                            new() {
                                Path = "HashAlgorithm", Label = "File hash",
                                VisibleWhen = new() { Path = "StoreType", Values = ["MultiFile"] },
                                Help = "The hash computed over every uploaded file, and with Same hash, same file what decides that two uploads are the same. SHA256 is the default for a new FileValue provider: two different files with the same MD5 can be made on purpose - and then one upload would be served as the other - and on current processors SHA256 is also the faster of the two. One set up before this option existed keeps MD5. Changing it only affects new uploads, which are not matched with files kept under the other hash.",
                            },
                            new() {
                                Path = "Id", Label = "FileValue provider id", ReadOnly = true,
                                Help = "Stored on every file uploaded into this FileValue provider, which is how a file value finds its bytes again. Generated when it is added, and never reused.",
                            },
                        ],
                    },
                },
            ],
        },
        new() {
            Id = "content", Title = "Content", Icon = "content",
            Groups = [
                new() {
                    Id = "content",
                    Title = "Content defaults",
                    Help = "The values used when a node, a file or a query does not state one of its own.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.DefaultCultureCode", Label = "Default culture", Picker = "cultures", Placeholder = "invariant",
                            Help = "The culture localized properties fall back to when a query names none. Empty means the invariant culture. It also decides how text is folded for search, so changing it on a database with content means re-indexing to get matching behavior.",
                        },
                        new() {
                            Path = "LocalSettings.DefaultReadAccess", Label = "Default read access",
                            Help = "Who may read a node type that does not declare its own read access. Everyone includes anonymous callers; Member requires a signed-in user; Admins locks it to administrators.",
                        },
                        new() {
                            Path = "LocalSettings.DefaultWriteAccess", Label = "Default write access",
                            Help = "Who may make, change, publish or delete nodes when neither the node nor its type names an edit or publish group. Leaving this at Everyone means unauthenticated callers can write. Administrators always may.",
                        },
                        new() {
                            Path = "LocalSettings.DefaultFileStore", Label = "Default FileValue provider", Picker = "fileStores",
                            Help = "The FileValue provider new uploads land in when the code does not name one. Empty uses an implicit MultiFile one on this database's own IO provider, one file per upload.",
                        },
                    ],
                },
                new() {
                    Id = "passwords",
                    Title = "Passwords",
                    Help = "How the database keeps the values of its password properties. A password is hashed with Argon2id unless its property allows it encrypted or as plain text and the code asks for that. "
                        + "The keys are secrets: keep them in configuration or user secrets, which the server never writes to its settings files, and keep a copy somewhere safe, as a lost key cannot be made again.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.Passwords.EncryptionKey", Label = "Encryption key", Secret = true, Generate = SettingGenerators.Key, Applies = SettingApplies.Reopen,
                            Help = "The key passwords kept encrypted are encrypted with (AES-256-GCM): 32 random bytes in base64, which the button makes. Without one no password can be kept encrypted. Losing it loses every encrypted password. "
                                + "To change it, move the old key to Passwords.OldEncryptionKeys in the settings file first, so the passwords encrypted with it can still be read.",
                        },
                        new() {
                            Path = "LocalSettings.Passwords.Pepper", Label = "Pepper", Secret = true, Generate = SettingGenerators.Key, Applies = SettingApplies.Reopen,
                            Help = "A secret every hash is made with besides its salt, so the hashes are of no use to whoever has the database without it. Optional, and set once, before the first password: losing or changing it makes every password hashed with it fail to verify.",
                        },
                        new() {
                            Path = "LocalSettings.Passwords.HashMemoryKiB", Label = "Hash memory", Unit = "KiB", Applies = SettingApplies.Reopen,
                            Help = "The memory one hash takes (Argon2's m). More makes guessing dearer for an attacker and each sign-in slower for the server. The default, 19456 (19 MiB), is OWASP's least for Argon2id. Passwords hashed before a change keep their own settings and still verify.",
                        },
                        new() {
                            Path = "LocalSettings.Passwords.HashIterations", Label = "Hash passes", Applies = SettingApplies.Reopen,
                            Help = "The passes over that memory (Argon2's t). 2 with 19 MiB is OWASP's least; with less memory, use more passes.",
                        },
                        new() {
                            Path = "LocalSettings.Passwords.HashParallelism", Label = "Hash lanes", Applies = SettingApplies.Reopen,
                            Help = "The lanes, and so the threads, one hash uses (Argon2's p). 1 leaves the other cores to other sign-ins.",
                        },
                    ],
                },
                new() {
                    Id = "encryption",
                    Title = "Encryption",
                    Help = "Encryption at rest: whoever gets the log file, a backup or the uploaded files without the key reads nothing of the content. Nothing is encrypted unless a switch below says so, also when a key is set, and a switch that is on without a key stops the database from opening. "
                        + "The key is a secret: keep it in configuration or user secrets, which the server never writes to its settings files, and keep a copy somewhere safe, as nothing encrypted can be read without it. "
                        + "Not covered, whatever the switches say: the indexes and state files, the task queue, the caches of service answers, the query and custom logs, converted files (thumbnails, web versions, transcripts) and temporary copies. Encrypt the volume they are on (BitLocker, LUKS) for those. "
                        + "A log has no tamper check: it is protected against reading, not against changes by someone who can write to the file. Uploaded files have one.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.Encryption.Key", Label = "Encryption key", Secret = true, Generate = SettingGenerators.Key, Applies = SettingApplies.Reopen,
                            Help = "The database's key (AES-256): 32 random bytes in base64, which the button makes. Each file is encrypted with a key of its own derived from it. Losing it loses everything encrypted with it. "
                                + "To change it, move the old key to Encryption.OldKeys in the settings file first: what was encrypted with it is still read, and moves to the new key when it is next converted or rewritten.",
                        },
                        new() {
                            Path = "LocalSettings.Encryption.EncryptLog", Label = "Encrypt log", Applies = SettingApplies.Reopen,
                            Help = "The log file, which holds every node and relation, and the secondary log. Timestamps, sizes and who wrote each transaction stay readable. A log file keeps the state it was made in: after turning this on or off, run the job encrypt-log, which converts the file in use with the database running, or wait for the next log truncation. An older Relatude.DB cannot open an encrypted log file.",
                        },
                        new() {
                            Path = "LocalSettings.Encryption.EncryptBackups", Label = "Encrypt backups", Applies = SettingApplies.Reopen,
                            Help = "Every backup written from now on, automatic or by hand, whatever Encrypt log says. A backup is restored whether it is encrypted or not, with the key in use or an old one, and the database's own log is then written as Encrypt log says.",
                        },
                        new() {
                            Path = "LocalSettings.Encryption.EncryptFiles", Label = "Encrypt files", Applies = SettingApplies.Reopen,
                            Help = "The files uploaded from now on, in every MultiFile FileValue provider. Files already there stay as they are until the job encrypt-files writes them again. Programs that need a file on disk (FFmpeg) are given a decrypted temporary copy. A SingleFile provider encrypts nothing: rewrite its files into a MultiFile one.",
                        },
                    ],
                },
                new() {
                    Id = "urls",
                    Title = "URLs",
                    Help = "How this database renders URLs for pages and for files. Everything in this section belongs to the built-in url manager, which is the one that runs unless code says otherwise. "
                        + "A url manager of your own, returned from CreateUrlManager in AddRelatudeDB, reads whatever it chooses: it may honour all of these, some of them or none, and nothing here can tell you which.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.UrlOptions.UrlFormat", Label = "Page URL format",
                            Help = "OnlyAddress gives readable paths built from node addresses. The id-based formats always resolve, even when an address changes, at the cost of readability.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.PrimaryBaseAddress", Label = "Base address", Placeholder = "/",
                            Help = "Prepended to every URL, pages and files alike. A path (\"/app\") keeps URLs relative; a scheme and host (\"https://www.site.com\") makes them absolute.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.BaseAddressPages", Label = "Page base address",
                            Help = "Added after the base address for page URLs only, e.g. \"/content\". Giving it its own scheme and host replaces the base address for pages.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.IncludeTrailingSlash", Label = "Trailing slash on pages",
                            Help = "Whether page URLs end in a slash. Pick one and keep it - the two forms are different URLs to search engines and to caches.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.Scheme", Label = "Scheme",
                            Help = "The scheme used when a URL has to be absolute and no request context says otherwise.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.MaxDepth", Label = "Maximum tree depth",
                            Help = "How far the walk up the parent chain may go before it gives up. It is the guard against a relation cycle turning URL building into an infinite loop.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.OwnHosts", Label = "Other hosts of this site", Placeholder = "staging.site.com, localhost",
                            Help = "Hosts this site is also served at, besides the sites' domains and the base addresses, separated by commas. A link in HTML or Markdown to one of them is stored by id, so it survives renames. A link to any other host is another site's and is kept as written, even when its path is one of this site's.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.AssetUrlStyle", Label = "File URL style",
                            Help = "AssetRoot puts file URLs under their own root. UnderPageUrl builds them on top of the owning page's URL, which keeps a file's address next to the page it belongs to.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.AssetUrlRoot", Label = "File URL root", Placeholder = "/assets/",
                            Help = "The path file URLs live under when the AssetRoot style is used.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.BaseAddressAssets", Label = "File base address",
                            Help = "Added after the base address for file URLs only. A CDN origin here (\"https://cdn.site.com\") moves file traffic off this server entirely.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.AssetUrlParamName", Label = "File URL parameter",
                            Help = "The query parameter carrying the file token in the UnderPageUrl style. Change it only if it collides with a parameter your application already uses.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.PropertyPathFormat", Label = "File target format",
                            Help = "How a file URL names which property of which node it points at. Encrypted hides it inside the token; the readable forms expose the node and property in the URL, which is friendlier to debug and to cache.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.AssetUrlFormat", Label = "File adjustment format",
                            Help = "How resize and crop instructions appear. Encrypted keeps them opaque, so only URLs your code produced are valid; readable forms let anyone request any size, which is a resource cost worth weighing.",
                        },
                        new() {
                            Path = "LocalSettings.UrlOptions.AssetUrlSignatureKey", Label = "File URL signing key", Generate = SettingGenerators.Guid, Sensitive = true,
                            Help = "Set a value here and file tokens are signed, so a tampered or guessed file URL stops resolving. The button makes a new random key. Empty leaves tokens unsigned. Changing it invalidates every file URL already handed out.",
                        },
                    ],
                },
                new() {
                    Id = "url-parents",
                    Title = "URL parent relations",
                    Help = "The relations the built-in url manager follows from a node up to its parent, which is what gives a page URL its path. "
                        + "They are consulted in order: the first entry whose child side accepts the node's type, and that actually finds a parent for it, is the one followed. "
                        + "That is how a single tree can be held together by more than one relation. Read by the built-in manager only, like the rest of this section.",
                    List = new() {
                        Path = "LocalSettings.UrlOptions.Parents",
                        ItemName = "parent relation",
                        LabelField = "ParentRelationName",
                        EmptyHelp = "No parent relation is configured, so the manager runs flat: every node is top level and its URL is its own address.",
                        // the source side is where the parent sits in a parent-to-children relation, which is
                        // the common direction; the property defaults to it, and saying so here keeps a new
                        // entry from depending on that default staying put
                        NewItem = new() { ["ParentIsRelationSource"] = "true" },
                        Fields = [
                            new() {
                                Path = "ParentRelationName", Label = "Relation", Placeholder = "PageTree",
                                Help = "CodeName or full name of the relation to follow. It is resolved against the data model when the database opens, and a name no relation answers to stops it from opening - a typo here is loud rather than quietly flat.",
                            },
                            new() {
                                Path = "ParentRelationId", Label = "Relation id",
                                Help = "The same relation named by id instead, for a model whose names may still move. Set it and the name above is ignored. One of the two has to be given.",
                            },
                            new() {
                                Path = "ParentIsRelationSource", Label = "Parent is the source side",
                                Help = "Which end of the relation the parent occupies. On means a node reaches its parent by following the relation from target back to source, which is how a parent-to-children relation reads. Turn it off for a relation that points from the child to its parent.",
                            },
                            new() {
                                Path = "Id", Label = "Entry id", ReadOnly = true,
                                Help = "Identifies this entry in the settings file so this page can edit and remove it. Generated when the entry is added, and nothing else refers to it.",
                            },
                        ],
                    },
                },
                new() {
                    Id = "images",
                    Title = "Images",
                    Help = "What the adaptive image format resolves to when a request does not ask for a specific one.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.ImageDefaultFormat", Label = "Default image format", Applies = SettingApplies.Live,
                            Help = "WebP is markedly smaller than Jpeg at the same quality; Jpeg is the safest for very old clients. Png is lossless, and much larger for photographs. "
                                + "Changing it converts every adaptive image again as it is next requested, under new URLs so browsers fetch the new files. The files converted before stay in the cache until it is cleared.",
                        },
                        new() {
                            Path = "LocalSettings.ImageDefaultQuality", Label = "Default image quality", Applies = SettingApplies.Live,
                            Help = "The encoder quality, 1-100. Above roughly 90 the file grows faster than the picture improves. "
                                + "Changing it converts every adaptive image that has no quality of its own again as it is next requested, under new URLs so browsers fetch the new files. The files converted before stay in the cache until it is cleared.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "performance", Title = "Performance", Icon = "performance",
            Groups = [
                new() {
                    Id = "memory",
                    Title = "Memory and caches",
                    Help = "How much memory this database may spend on caching, before it starts re-reading from disk.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.NodeCacheSizeGb", Label = "Node cache", StaysHere = true, Unit = "GB",
                            Help = "Holds decoded nodes in memory. Too small and every read hits storage again; too large and the process competes with everything else on the machine. Sized at open, so it takes a reopen to change.",
                        },
                        new() {
                            Path = "LocalSettings.SetCacheSizeGb", Label = "Result set cache", StaysHere = true, Unit = "GB",
                            Help = "Holds the id sets that queries build, so a repeated filter is answered without touching the indexes. This is what makes faceted search fast on a warm database.",
                        },
                        new() {
                            Path = "LocalSettings.AutoPurgeCache", Label = "Purge caches in the background", Applies = SettingApplies.Live,
                            Help = "Trims cached entries that are past their budget instead of waiting for the next read to notice. Off, memory is only released when a cache is next used.",
                        },
                        new() {
                            Path = "LocalSettings.AutoPurgeCacheIntervalInMinutes", Label = "Purge interval", Unit = "minutes", Applies = SettingApplies.Live,
                            Help = "How often the purge runs. Frequent purges keep memory flat at the cost of dropping entries that were about to be used again.",
                        },
                        new() {
                            Path = "LocalSettings.AutoPurgeCacheLowerSizeLimitInMb", Label = "Purge floor", StaysHere = true, Unit = "MB", Applies = SettingApplies.Live,
                            Help = "Caches below this size are left alone, so a small working set is not thrown away for nothing.",
                        },
                        new() {
                            Path = "LocalSettings.DoNotCacheMapperFile", Label = "Do not cache the mapper assembly",
                            Help = "The mapper between your model classes and stored nodes is compiled once and cached as a file. Turning the cache off recompiles it on every open - slower starts, but no stale mapper while you iterate on the model.",
                        },
                    ],
                },
                new() {
                    Id = "queries",
                    Title = "Heavy queries",
                    Help = "What keeps one expensive query from costing everyone else. A query reads the nodes it returns from the log after it has let go of the store's lock, so writes and other queries go on beside it; these limit and report the ones that are heavy anyway.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.MaxQueryDurationInSeconds", Label = "Query time limit", Unit = "seconds", Applies = SettingApplies.Live,
                            Help = "A query still running after this long is stopped with an error, at its next check - between batches of nodes read and rows evaluated. 0 sets no limit. A query can also be stopped by hand, from the Query page or with a cancellation token on its query context.",
                        },
                        new() {
                            Path = "LocalSettings.WarnWhenQueryReadsNodesFromDisk", Label = "Warn when a query reads more nodes than", Unit = "nodes", Applies = SettingApplies.Live,
                            Help = "A query reading more nodes than this from the log file is noted in the system log, at most once a minute: it is slow, and it pushes what other queries use out of the node cache. Page the result or filter on indexed properties to bring it down. 0 turns the warning off.",
                        },
                    ],
                },
                new() {
                    Id = "durability",
                    Title = "Durability",
                    Help = "How eagerly writes are pushed from memory to disk. This is the trade-off between write latency and how much of the most recent work a power loss could cost.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.FlushDiskOnEveryTransactionByDefault", Label = "Flush on every transaction", Applies = SettingApplies.Live,
                            Help = "Every commit waits for the disk before it returns, so nothing acknowledged is ever lost. It costs a disk round-trip per transaction; individual calls can still ask for a flush when this is off.",
                        },
                        new() {
                            Path = "LocalSettings.DeepFlushDisk", Label = "Deep flush", Applies = SettingApplies.Live,
                            Help = "Asks the drive to empty its own write cache too, not just the operating system's. This is what survives a power cut on consumer hardware, and it is markedly slower.",
                        },
                        new() {
                            Path = "LocalSettings.ForceDiskFlushAfterActionCountLimit", Label = "Force flush after", Unit = "actions", Applies = SettingApplies.Live,
                            Help = "An upper bound on unflushed work: once this many actions are queued, the next commit flushes whatever the other settings say. It caps both memory use and how much a crash can cost.",
                        },
                        new() {
                            Path = "LocalSettings.AutoFlushDiskInBackground", Label = "Flush in the background",
                            Help = "A timer flushes pending writes so commits do not have to. This is what makes the default configuration fast without leaving writes in memory indefinitely.",
                        },
                        new() {
                            Path = "LocalSettings.AutoFlushDiskIntervalInSeconds", Label = "Background flush interval", Unit = "seconds",
                            Help = "How often that timer runs, and so roughly the worst-case age of a write that a crash could lose.",
                        },
                        new() {
                            Path = "LocalSettings.DelayAutoDiskFlushIfBusy", Label = "Delay flush while busy", Applies = SettingApplies.Live,
                            Help = "Skips a background flush while the database is under load, keeping the disk free for the work in front of it. The delay is bounded by the next setting.",
                        },
                        new() {
                            Path = "LocalSettings.MaxDelayAutoDiskFlushIfBusyInSeconds", Label = "Maximum flush delay", Unit = "seconds", Applies = SettingApplies.Live,
                            Help = "How long a busy database may postpone flushing before it flushes anyway. Without this bound, sustained load would keep writes in memory forever.",
                        },
                        new() {
                            Path = "LocalSettings.BusyThresholdActivitiesLast10Sec", Label = "Busy threshold, write actions", Unit = "per 10 s", Applies = SettingApplies.Live,
                            Help = "Write actions in the last ten seconds above which the database counts as busy, for every setting that defers work while busy.",
                        },
                        new() {
                            Path = "LocalSettings.BusyThresholdQueriesLast10Sec", Label = "Busy threshold, queries", Unit = "per 10 s", Applies = SettingApplies.Live,
                            Help = "The same test for reads. Raise both on a server that is always somewhat busy, or background maintenance never gets a turn.",
                        },
                    ],
                },
                new() {
                    Id = "snapshots",
                    Title = "Index snapshots",
                    Help = "Opening a database replays its transaction log. A snapshot is the shortcut: the state as of a point in the log, so only what came after it has to be replayed. It is a start-up time optimization, never a source of truth.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.AutoSaveIndexStates", Label = "Save snapshots automatically", Applies = SettingApplies.Live,
                            Help = "Off, every open replays the whole log from the beginning, which on a large database is minutes rather than seconds.",
                        },
                        new() {
                            Path = "LocalSettings.AutoSaveIndexStatesIntervalInMinutes", Label = "Snapshot interval", Unit = "minutes", Applies = SettingApplies.Live,
                            Help = "The soonest a new snapshot is written. Writing one costs a pass over the indexes, so this is start-up speed traded against background work.",
                        },
                        new() {
                            Path = "LocalSettings.AutoSaveIndexStatesActionCountLowerLimit", Label = "Minimum actions", Unit = "actions", Applies = SettingApplies.Live,
                            Help = "Skips the snapshot until at least this many actions have accumulated since the last one - a quiet database does not rewrite the same state hourly.",
                        },
                        new() {
                            Path = "LocalSettings.AutoSaveIndexStatesActionCountUpperLimit", Label = "Forced at", Unit = "actions", Applies = SettingApplies.Live,
                            Help = "Above this many unsnapshotted actions the snapshot is written even while the database is busy, so replay time cannot grow without limit.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "search", Title = "Search & AI", Icon = "search",
            Groups = [
                new() {
                    Id = "indexes",
                    Title = "Indexes",
                    Help = "Which engine backs each kind of index, chosen from the engines configured in the three groups below. The memory index is rebuilt from the log at every open - fastest to query, slowest to start, and bounded by RAM. A disk engine keeps its data on disk between opens. Changing a default moves every index of that kind, so the database rebuilds them at the next open.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.DefaultValueIndex", Label = "Value index engine", Picker = "valueIndexes",
                            Help = "The engine behind every value index that does not state otherwise. Memory keeps them all in RAM, so opening a large database has to rebuild every one of them. Add engines to choose from under Value index engines.",
                        },
                        new() {
                            Path = "LocalSettings.DefaultTextIndex", Label = "Text index engine", Picker = "textIndexes",
                            Help = "The engine behind the full-text word indexes. Text indexes are the expensive ones to rebuild, so keeping them on a disk engine matters most on large databases. Add engines to choose from under Text index engines.",
                        },
                        new() {
                            Path = "LocalSettings.DefaultVectorIndex", Label = "Vector index engine", Picker = "vectorIndexes",
                            Help = "The engine behind the semantic indexes, which only exist with an AI provider configured. Memory scans every vector - exact, and fine up to tens of thousands; the disk engines are approximate and stay fast into the millions. Add engines to choose from under Vector index engines.",
                        },
                        new() {
                            Path = "LocalSettings.PersistedValueIndexFolderPath", Label = "Index folder", StaysHere = true, Placeholder = "next to the database files",
                            Help = "Where the disk engines put their files; each engine gets a folder of its own, named by its id. A relative path is resolved against the server data folder. Empty follows the index storage provider, then the database one. Point it at fast local disk when the database lives on network storage.",
                        },
                        new() {
                            Path = "LocalSettings.StateStore", Label = "State store",
                            Help = "Where the node maps live that are otherwise rebuilt into memory at every open: the guid to id map, each node's position in the log, addresses and relations. Memory keeps them in RAM and saves them as one snapshot file. Native keeps them in the built-in disk store next to the index engines, so RAM use is bounded by the budget below and opening no longer grows with the number of nodes. Changing it rebuilds the state from the log at the next open.",
                        },
                        new() {
                            Path = "LocalSettings.StateStoreMaxMemoryUsageInMb", Label = "State store memory (MB)", StaysHere = true,
                            Help = "The cache budget of the Native state store. A budget, not an allocation: a small database never grows into it. Not used by the Memory store.",
                        },
                        new() {
                            Path = "LocalSettings.MemoryMapIndexFiles", Label = "Memory-map index files", StaysHere = true,
                            Help = "Whether the Native index engine and state store write large batches through a memory-mapped view of their file, which is faster. Auto maps on a local disk and not on a network share, such as the home folder of an Azure App Service: a file server can keep a mapped file held after the process that mapped it is gone, and the next process then cannot open it. On and Off decide it whatever the disk. Applies at the next open.",
                        },
                        new() {
                            Path = "LocalSettings.EnableTextIndexByDefault", Label = "Index text by default",
                            Help = "Whether string properties are full-text indexed unless they say otherwise. Indexing everything makes WhereSearch work everywhere, at the cost of index size and write throughput. Turned on, the nodes already stored are indexed in the background from the next open.",
                        },
                        new() {
                            Path = "LocalSettings.EnableInstantTextIndexingByDefault", Label = "Index text immediately",
                            Help = "New text is searchable the moment the transaction commits, instead of shortly after via the background queue. It moves indexing cost into the write path, so bulk imports get slower.",
                        },
                        new() {
                            Path = "LocalSettings.CultureSensitiveTextIndex", Label = "Search index per culture",
                            Help = "Gives the search index a copy per culture, so a search in a culture finds the words of the version its readers read, falling back as they do. Off, the search index holds one version of each node: the one a reader of no culture reads. It costs a copy of the search index per culture. The semantic index stays one. Changing it makes the search indexes again at the next open.",
                        },
                        new() {
                            Path = "LocalSettings.EnableLinkIndex", Label = "Index links", Applies = SettingApplies.Live,
                            Help = "Keeps an index of what every published version links to, in its reference properties and in its HTML and Markdown: other nodes, their files, and URLs. It answers what links to a node or an address, and the query methods WhereLinksTo and WhereLinksToUrl. The links are read in the background by the text indexing task, and a node is written again only when its links changed. Turned on, every node that can hold a link is queued. Turned off, nothing more is read and what is indexed stays; the job clear-links empties it.",
                        },
                        new() {
                            Path = "LocalSettings.EnableSemanticIndexByDefault", Label = "Semantic index by default",
                            Help = "Embeds indexed text with the AI provider so queries can match by meaning as well as by word. It needs a working AI provider below, and every indexed value costs an embedding call.",
                        },
                    ],
                },
                new() {
                    Id = "file-analysis",
                    Title = "File analysis",
                    Help = "What the database learns about the files uploaded to file properties, in the background after each upload: a title, a description, keywords, a focus point and the things in a picture from Image AI, a picture's crop mode and background, and the text of documents, pictures and recordings from File to text. The results are kept in the file value (TextExtract and the typed meta read with FileValue.GetMeta()) and go into the node's search text. A file property can say otherwise for itself, with ImageMetaAnalysis, ImageCropModeAnalysis, FileTextIndexing and VideoAndAudioFileTextIndexing on its [FileProperty] attribute or in the model editor. Each file analysed is charged to this installation's license. Files uploaded before a switch was turned on are analysed when the text index is rebuilt (Storage › Maintenance › Rebuild text index, or the reindex-text job).",
                    Settings = [
                        new() {
                            Path = "LocalSettings.EnableImageMetaAnalysisByDefault", Label = "Image meta analysis by default", Applies = SettingApplies.Live,
                            Help = "Sends every uploaded picture to Image AI, which gives it a title, a description, keywords, the point it is about and the things in it. The focus point and the keywords are kept in the file's meta, and the words make the picture findable by search. Costs one Image AI call per picture.",
                        },
                        new() {
                            Path = "LocalSettings.EnableImageCropModeAnalysisByDefault", Label = "Image crop mode analysis by default", Applies = SettingApplies.Live,
                            Help = "Asks Image AI whether every uploaded picture is a graphic - a logo, an illustration, a diagram, a screenshot, a product alone on a plain ground - or a photograph, and sets its crop mode when the AI is sure: Fit for a graphic, shown whole, Fill for a photograph, cropped about its focus point to fill a shape of another size. A picture left fitted whole gets the colour of its edges as its background, so the room around it looks like more of it. Costs one Image AI call per picture.",
                        },
                        new() {
                            Path = "LocalSettings.EnableFileTextIndexingByDefault", Label = "File text indexing by default", Applies = SettingApplies.Live,
                            Help = "Reads the text of every uploaded document - PDFs, Office files, e-mails, e-books, plain text - and of pictures, by OCR, with File to text, and makes the node findable by it. Costs one File to text call per file; a file the service does not read is skipped without charge.",
                        },
                        new() {
                            Path = "LocalSettings.EnableVideoAndAudioFileTextIndexingByDefault", Label = "Video and audio transcripts by default", Applies = SettingApplies.Live,
                            Help = "Transcribes the speech of every uploaded recording and video with File to text, so what is said makes the node findable. The transcript is kept with when each line is spoken, so it can also be written as subtitles. A long recording is sent in parts, each charged as a file; a video's sound is taken out on this server by the built-in video converter.",
                        },
                    ],
                },
                indexEngineList("value-index-engines", "Value index engines", "LocalSettings.ValueIndexes",
                    "The disk engines the value indexes can run on. Only the engine chosen as Value index engine above actually runs; the others are ready to be chosen. Two engines of the same kind with different memory budgets are how one database can be tuned differently later.",
                    "No value index engine is configured, so the value indexes can only live in memory.",
                    IndexEngineTypes.Native, [
                        new() { Value = IndexEngineTypes.Native, Hint = "the built-in disk engine" },
                    ],
                    "Native is the built-in key-value engine and needs nothing installed. Anything else is taken as the full type name of a custom engine.",
                    "How much the engine may spend on its page cache and write buffers. It is a bound, not an allocation: a small index never grows into it. 0 makes the engine use as little as it can and read everything from disk."),
                indexEngineList("text-index-engines", "Text index engines", "LocalSettings.TextIndexes",
                    "The disk engines the full-text word indexes can run on. Only the engine chosen as Text index engine above actually runs.",
                    "No text index engine is configured, so the word indexes can only live in memory - and are rebuilt from the log at every open.",
                    IndexEngineTypes.Native, [
                        new() { Value = IndexEngineTypes.Native, Hint = "the built-in disk text index" },
                    ],
                    "Native is the built-in disk text index and needs nothing installed. Anything else is taken as the full type name of a custom engine.",
                    "How much the engine may hold in memory for searching: decoded dictionary blocks and postings. 0 makes it read everything from disk."),
                indexEngineList("vector-index-engines", "Vector index engines", "LocalSettings.VectorIndexes",
                    "The disk engines the semantic (vector) indexes can run on. Only the engine chosen as Vector index engine above actually runs, and only on a database with an AI provider.",
                    "No vector index engine is configured, so the semantic indexes can only live in memory, where every search scans every vector.",
                    IndexEngineTypes.IVS, [
                        new() { Value = IndexEngineTypes.IVS, Hint = "clustered index, cheaper to build" },
                        new() { Value = IndexEngineTypes.HNSW, Hint = "graph index, higher recall" },
                    ],
                    "HNSW keeps a navigation graph in memory and reaches high recall at a higher build cost. IVS clusters the vectors and reads the nearest clusters from disk, which is cheaper to build and to hold. Anything else is taken as the full type name of a custom engine.",
                    "How much memory the engine may use. For HNSW the graph itself always stays resident - that is the floor, and a smaller budget is exceeded with a warning - and the budget decides whether the full vectors are mirrored beside it. For IVS it is the cluster cache. 0 keeps only what the engine cannot do without.",
                    // the choice between them turns on recall, build time and memory at a given corpus
                    // size, which is a table rather than a sentence
                    new SettingLink { Url = "https://db.relatude.com/vector-matrix.html", Text = "Compare the vector index engines" }),
                new() {
                    Id = "ai",
                    Title = "AI provider",
                    Help = "The service behind embeddings (semantic search) and completions. Leave it empty on a database that uses neither.",
                    Settings = [
                        new() {
                            Path = "AISettings.TypeName", Label = "Provider type", Placeholder = "AzureAI",
                            Help = "Selects the provider implementation. The built-in ones are listed; anything else is taken as the full type name of a custom provider. It is resolved by name when the database opens, so a typo shows up as a start-up error.",
                            // the names LateBindings.CreateAiProvider knows; LateBindingsTests checks they stay in step
                            Suggestions = [
                                new() { Value = "AzureAI", Hint = "the default" },
                                new() { Value = "OpenAI", Hint = "api.openai.com" },
                                new() { Value = "Anthropic", Hint = "needs a separate embedding endpoint" },
                                // the constant, so the name offered here, the one CreateAiProvider
                                // answers to and the one the model lists are fetched for are one string
                                new() { Value = RelatudeServicesAIProvider.ShortName, Hint = "billed to your Relatude license, no vendor account" },
                                new() { Value = "Dummy", Hint = "fixed vectors, for tests" },
                            ],
                        },
                        new() { Path = "AISettings.Name", Label = "Display name", Help = "A label for this configuration in the admin UI. Not sent to the service." },
                        new() {
                            Path = "AISettings.ServiceUrl", Label = "Service URL",
                            Help = "The endpoint the provider calls. Set it for Azure deployments, self-hosted gateways and proxies; leave it empty to use the provider's own default.",
                        },
                        new() {
                            Path = "AISettings.ApiKey", Label = "API key", Secret = true,
                            Help = "The vendor's API key. With the Relatude service leave it empty: calls are charged to this installation's own license, whose API key is set under License, and a key here is only used while the installation has none. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "AISettings.ApiVersion", Label = "API version",
                            Help = "Overrides the api-version query parameter for providers that take one, such as Azure OpenAI.",
                        },
                        new() {
                            // the Relatude service publishes the names it takes, so they are offered
                            // as a list; every other provider takes the vendor's own model name and
                            // gets an empty list, which leaves the plain text field
                            Path = "AISettings.EmbeddingModel", Label = "Embedding model",
                            Picker = SettingPickers.AiEmbeddingModels, AllowCustom = true, PickerWhen = relatudeAiService(),
                            Help = "The model used to turn text into vectors. Changing it changes the vector space, so an existing semantic index has to be rebuilt to stay comparable. With the Relatude service the models it offers are listed here; with any other provider this is the vendor's own model name.",
                        },
                        new() {
                            Path = "AISettings.ModelDimensions", Label = "Embedding dimensions",
                            Help = "The vector length the model returns. Leave it empty and the first vector settles it, which is what the model decides anyway - so choosing the embedding model is normally the whole of the choice. Set it only to pin the length up front; a value that disagrees with the model is then an error rather than a silent mismatch.",
                        },
                        new() {
                            Path = "AISettings.EmbeddingServiceUrl", Label = "Embedding endpoint",
                            Help = "Only when embeddings come from a different endpoint than completions. Required for providers without an embeddings API, where it must point at an OpenAI-compatible one.",
                        },
                        new() { Path = "AISettings.EmbeddingApiKey", Label = "Embedding API key", Secret = true, Help = "The key for that separate embedding endpoint. Falls back to the main API key when empty." },
                        new() {
                            Path = "AISettings.CompletionModel", Label = "Completion model",
                            Picker = SettingPickers.AiCompletionModels, AllowCustom = true, PickerWhen = relatudeAiService(),
                            Help = "The model used for text generation, for code that asks the store for completions. With the Relatude service the models it offers are listed here; with any other provider this is the vendor's own model name.",
                        },
                        new() {
                            Path = "AISettings.MaxOutputTokens", Label = "Max output tokens",
                            Help = "Upper bound on a completion's length. Sent only when set; providers that require it default to 4096.",
                        },
                        new() {
                            Path = "AISettings.CacheType", Label = "Embedding cache",
                            Help = "Remembers the vector for text already embedded, so a reindex does not pay for it twice. None calls the service every time, which is the expensive option.",
                        },
                        new() {
                            Path = "AISettings.FilePath", Label = "Embedding cache folder", StaysHere = true, Placeholder = "next to the index files",
                            Help = "Where the embedding cache is kept. A relative path is resolved against the server data folder. Deleting the folder only costs the money to embed that text again.",
                        },
                        new() {
                            Path = "AISettings.DefaultSemanticRatio", Label = "Default semantic ratio",
                            Help = "How much a search leans on meaning versus matching words, from 0 (keywords only) to 1 (meaning only), when a query does not say. Individual queries can always override it.",
                        },
                        new() {
                            Path = "AISettings.DefaultMinimumSimilarity", Label = "Default minimum similarity",
                            Help = "The similarity below which a semantic hit is discarded. Too low and every query returns something vaguely related; too high and near-misses disappear.",
                        },
                        new() { Path = "AISettings.MaxCharsInBatch", Label = "Max characters per batch", Help = "Caps how much text is sent in one embedding request. Lower it when the provider rejects large batches. Defaults to 50 000." },
                        new() { Path = "AISettings.MaxCountInBatch", Label = "Max items per batch", Help = "Caps how many texts go in one embedding request. Defaults to 500." },
                        new() { Path = "AISettings.MaxCharsOfEach", Label = "Max characters per item", Help = "Longer values are truncated before embedding. This bounds the cost of one very long document. Defaults to 20 000." },
                    ],
                },
            ],
        },
        new() {
            Id = "messaging", Title = "Messaging", Icon = "messaging",
            Groups = [
                new() {
                    Id = "sms",
                    Title = "SMS provider",
                    Help = "How this database sends text messages. Nothing in the database sends one by itself: this is for your own code, which reaches it as NodeStore.Services.SMS. Leave it empty on a database that sends none.",
                    Settings = [
                        new() {
                            Path = "SMSSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesSMSProvider.ShortName,
                            // the names LateBindings.CreateSmsProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it sends through the hosted Relatude SMS service and charges each message to this installation's license, so it needs no service URL or API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesSMSProvider.ShortName, Hint = "billed to your Relatude license, no gateway account" },
                            ],
                        },
                        new() {
                            Path = "SMSSettings.ServiceUrl", Label = "Service URL", HiddenWhen = relatudeSmsService(),
                            Help = "The endpoint the custom provider calls.",
                        },
                        new() {
                            Path = "SMSSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeSmsService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "SMSSettings.From", Label = "Sender", Placeholder = "the service's own",
                            Help = "What the message appears to come from; leave it empty to use the service's own. The Relatude service only sends as a sender approved for the license - a name of up to 11 letters and digits, or a phone number with its country code - which is requested on the license's page in Relatude Services and approved by Relatude. Any other is refused before anything is sent. A custom provider's gateway decides its own senders.",
                        },
                    ],
                },
                new() {
                    Id = "email",
                    Title = "E-mail provider",
                    Help = "How this database sends e-mail. Nothing in the database sends one by itself: this is for your own code, which reaches it as NodeStore.Services.Email. Leave it empty on a database that sends none.",
                    Settings = [
                        new() {
                            Path = "EmailSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesEmailProvider.ShortName,
                            // the names LateBindings.CreateEmailProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it sends through the hosted Relatude Email service and charges every recipient to this installation's license, from its \"email\" credit account, so it needs no service URL or API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesEmailProvider.ShortName, Hint = "billed to your Relatude license, no mail account" },
                            ],
                        },
                        new() {
                            Path = "EmailSettings.ServiceUrl", Label = "Service URL", HiddenWhen = relatudeEmailService(),
                            Help = "The endpoint the custom provider calls.",
                        },
                        new() {
                            Path = "EmailSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeEmailService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "EmailSettings.From", Label = "Sender address", Placeholder = "the service's own",
                            Help = "The address a message comes from when the code names none; leave it empty to use the service's own. The Relatude service only sends as an address at a domain approved for the license - any address at it - which is requested on the license's page in Relatude Services and approved by Relatude. Any other is refused before anything is sent. A custom provider's mail service decides its own senders.",
                        },
                        new() {
                            Path = "EmailSettings.FromName", Label = "Sender name",
                            Help = "The name shown beside the sender address, such as \"My Shop\". Only used with the address above: a message that names a sender of its own gives its own name.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "services", Title = "Services", Icon = "services",
            Groups = [
                new() {
                    Id = "imaging",
                    Title = "Image AI",
                    Help = "Creating images, changing them and saying what they show. Your own code reaches it as NodeStore.Services.Imaging; the database itself calls it only for image meta and crop mode analysis, when they are turned on under Search & AI › File analysis. It is there without any settings, calling the hosted Relatude Imaging service with this installation's license, and nothing is charged until it is called.",
                    Settings = [
                        new() {
                            Path = "ImagingSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesImagingProvider.ShortName,
                            // the names LateBindings.CreateImagingProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it calls the hosted Relatude Imaging service and charges each call to this installation's license, from its \"ai_image\" credit account, so it needs no API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesImagingProvider.ShortName, Hint = "billed to your Relatude license, no vendor account" },
                            ],
                        },
                        new() {
                            Path = "ImagingSettings.ServiceUrl", Label = "Service URL", Placeholder = RelatudeServicesImagingProvider.DefaultServiceUrl,
                            Help = "Where the service is. Empty is the hosted Relatude Imaging service; set it to call a self-hosted or test deployment of the service, or the endpoint a custom provider calls.",
                        },
                        new() {
                            Path = "ImagingSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeImagingService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "ImagingSettings.CacheType", Label = "Answer cache",
                            Help = "Keeps what the service answered on this server - what an image shows, the answers to questions about it, that it stands the right way up - so the same question is not sent, nor paid for, twice. Native keeps them in a file beside the AI embedding cache for 90 days; Memory only until the database is closed; None asks the service every time. The images the service makes are never kept: the application stores those itself.",
                        },
                    ],
                },
                new() {
                    Id = "filetotext",
                    Title = "File to text",
                    Help = "The plain text of files - documents, spreadsheets, presentations, e-mails, e-books, PDFs, pictures read by OCR, and recordings and videos transcribed with when each line is spoken - for your own code to index or show, which reaches it as NodeStore.Services.FileToText; the database itself calls it only for file text indexing, when that is turned on under Search & AI › File analysis. It is there without any settings, calling the hosted Relatude FileToText service with this installation's license, and nothing is charged until it is called. A video's sound is taken out on this server by the built-in video converter, which downloads FFmpeg the first time it is needed.",
                    Settings = [
                        new() {
                            Path = "FileToTextSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesFileToTextProvider.ShortName,
                            // the names LateBindings.CreateFileToTextProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it calls the hosted Relatude FileToText service and charges each file to this installation's license, from its \"filetotext\" credit account, so it needs no API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesFileToTextProvider.ShortName, Hint = "billed to your Relatude license, no vendor account" },
                            ],
                        },
                        new() {
                            Path = "FileToTextSettings.ServiceUrl", Label = "Service URL", Placeholder = RelatudeServicesFileToTextProvider.DefaultServiceUrl,
                            Help = "Where the service is. Empty is the hosted Relatude FileToText service; set it to call a self-hosted or test deployment of the service, or the endpoint a custom provider calls.",
                        },
                        new() {
                            Path = "FileToTextSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeFileToTextService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "FileToTextSettings.CacheType", Label = "Answer cache",
                            Help = "Keeps the text of every file read on this server, by what the file holds and the languages asked for, so a file indexed again is not sent, nor paid for, twice. Native keeps them in a file beside the AI embedding cache for 90 days; Memory only until the database is closed; None asks the service every time.",
                        },
                    ],
                },
                new() {
                    Id = "translation",
                    Title = "Translation",
                    Help = "Texts translated, and the languages they are in found, many in one call - for your own code, which reaches it as NodeStore.Services.Translation. It is there without any settings, calling the hosted Relatude Translation service with this installation's license, and nothing is charged until code calls it.",
                    Settings = [
                        new() {
                            Path = "TranslationSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesTranslationProvider.ShortName,
                            // the names LateBindings.CreateTranslationProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it calls the hosted Relatude Translation service and charges each call to this installation's license, from its \"translation\" credit account, so it needs no API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesTranslationProvider.ShortName, Hint = "billed to your Relatude license, no vendor account" },
                            ],
                        },
                        new() {
                            Path = "TranslationSettings.ServiceUrl", Label = "Service URL", Placeholder = RelatudeServicesTranslationProvider.DefaultServiceUrl,
                            Help = "Where the service is. Empty is the hosted Relatude Translation service; set it to call a self-hosted or test deployment of the service, or the endpoint a custom provider calls.",
                        },
                        new() {
                            Path = "TranslationSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeTranslationService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "TranslationSettings.CacheType", Label = "Answer cache",
                            Help = "Keeps every text translated, and every language found, on this server, text by text, so a label or a product name is translated, and paid for, once. Native keeps them in a file beside the AI embedding cache for 90 days; Memory only until the database is closed; None asks the service every time.",
                        },
                    ],
                },
                new() {
                    Id = "voice",
                    Title = "Voice",
                    Help = "Texts read aloud, as MP3 or WAV files, by a voice you choose or the service's own for a language - for your own code, which reaches it as NodeStore.Services.Voice. It is there without any settings, calling the hosted Relatude Voice service with this installation's license, and nothing is charged until code calls it. A sound you serve to visitors belongs in a file property: the cache below keeps only so much, and for 90 days.",
                    Settings = [
                        new() {
                            Path = "VoiceSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesVoiceProvider.ShortName,
                            // the names LateBindings.CreateVoiceProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it calls the hosted Relatude Voice service and charges each call to this installation's license, from its \"voice\" credit account, so it needs no API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesVoiceProvider.ShortName, Hint = "billed to your Relatude license, no vendor account" },
                            ],
                        },
                        new() {
                            Path = "VoiceSettings.ServiceUrl", Label = "Service URL", Placeholder = RelatudeServicesVoiceProvider.DefaultServiceUrl,
                            Help = "Where the service is. Empty is the hosted Relatude Voice service; set it to call a self-hosted or test deployment of the service, or the endpoint a custom provider calls.",
                        },
                        new() {
                            Path = "VoiceSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeVoiceService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                        new() {
                            Path = "VoiceSettings.CacheType", Label = "Sound cache",
                            Help = "Keeps the sound the service made on this server, so the same text in the same voice is read, and paid for, once. Native keeps it as files beside the AI embedding cache for 90 days; Memory only until the database is closed; None asks the service every time.",
                        },
                        new() {
                            Path = "VoiceSettings.CacheMaxSizeInMb", Label = "Sound cache size", Unit = "MB",
                            Help = "How much sound the Native cache keeps. The least lately used goes first. An hour of MP3 is about 43 MB, an hour of WAV about 170 MB.",
                        },
                    ],
                },
                new() {
                    Id = "iplookup",
                    Title = "IP lookup",
                    Help = "Who is behind a request - where its address is, whether it is a bot's, what its user agent says - and the bot check a page can carry, whose browser reports to this server whether it is driven by a bot - a bot's report counts for everyone at its address - for your own code to log or analyse traffic with, which reaches it as NodeStore.Services.IPLookup. It is there without any settings, calling the hosted Relatude IP lookup service with this installation's license, which needs the feature \"iplookup\". Only this server calls the service: the bot check is served, and its reports taken, under the server's info path (Hosting). Nothing is charged.",
                    Settings = [
                        new() {
                            Path = "IPLookupSettings.TypeName", Label = "Provider type", Placeholder = RelatudeServicesIPLookupProvider.ShortName,
                            // the names LateBindings.CreateIPLookupProvider knows; SettingsCatalogTests checks they stay in step
                            Help = "Selects the provider implementation. The Relatude service is the only one built in, and what an empty value means: it calls the hosted Relatude IP lookup service with this installation's license, which needs the feature \"iplookup\", so it needs no API key here. Anything else is taken as the full type name of a custom provider and resolved when the database opens, so a typo shows up as a start-up error.",
                            Suggestions = [
                                new() { Value = RelatudeServicesIPLookupProvider.ShortName, Hint = "with your Relatude license, nothing charged" },
                            ],
                        },
                        new() {
                            Path = "IPLookupSettings.ServiceUrl", Label = "Service URL", Placeholder = RelatudeServicesIPLookupProvider.DefaultServiceUrl,
                            Help = "Where the service is. Empty is the hosted Relatude IP lookup service; set it to call a self-hosted or test deployment of the service, or the endpoint a custom provider calls. Only this server calls it, so it may be an address browsers cannot reach.",
                        },
                        new() {
                            Path = "IPLookupSettings.ApiKey", Label = "API key", Secret = true, HiddenWhen = relatudeIPLookupService(),
                            Help = "The key the custom provider sends with. Keep it in appsettings, an environment variable or user secrets rather than the settings file - configuration values are never written back to disk.",
                        },
                    ],
                },
            ],
        },
        new() {
            Id = "maintenance", Title = "Maintenance", Icon = "maintenance",
            Groups = [
                new() {
                    Id = "backup",
                    Title = "Backup",
                    Help = "Automatic copies of the transaction log, written to the backup storage provider. They are kept in generations: the first backup of each hour, day, week, month and year is kept for as many of those periods as the generation's copies kept says, and the rest are deleted. A backup is taken once an hour - or once a day when no hourly copies are kept, once a week when no daily ones are kept either, and so on. With every generation at 0 no automatic backup is taken, and the ones already there are deleted unless marked keep.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.AutoBackUp", Label = "Back up automatically", Applies = SettingApplies.Live,
                            Help = "Off, the only backups are the ones taken by hand from the Storage section. Turning it on for the first time takes effect when the database is next opened.",
                        },
                        new() { Path = "LocalSettings.NoHourlyBackUps", Label = "Hourly copies kept", Applies = SettingApplies.Live, Help = "How many hourly backups to keep before they are thinned into daily ones. This is the window for undoing a mistake made minutes ago. 0 takes no hourly backups at all: the automatic backup then runs once a day." },
                        new() { Path = "LocalSettings.NoDailyBackUps", Label = "Daily copies kept", Applies = SettingApplies.Live, Help = "How far back you can restore day by day. With this and the hourly copies at 0, the automatic backup runs once a week." },
                        new() { Path = "LocalSettings.NoWeeklyBackUps", Label = "Weekly copies kept", Applies = SettingApplies.Live, Help = "Weekly generations, for damage noticed after a few days." },
                        new() { Path = "LocalSettings.NoMonthlyBackUps", Label = "Monthly copies kept", Applies = SettingApplies.Live, Help = "Monthly generations. Each generation costs a full copy of the log, so weigh these against the storage they occupy." },
                        new() { Path = "LocalSettings.NoYearlyBackUps", Label = "Yearly copies kept", Applies = SettingApplies.Live, Help = "Yearly generations, usually kept for retention rules rather than for recovery." },
                        new() {
                            Path = "LocalSettings.TruncateBackups", Label = "Truncate backups", Applies = SettingApplies.Live,
                            Help = "Writes each backup as the current state instead of the full history, which makes the files far smaller. The cost is that those backups can no longer be reverted to a point in time before they were taken.",
                        },
                        new() {
                            Path = "LocalSettings.SecondaryBackupLog", Label = "Enable secondary db log",
                            Help = "This log is never truncated and provides a passive and complete record of all transactions since it was enabled.",
                            Confirm = new() {
                                Value = "true",
                                Title = "Turn on the secondary log?",
                                Text = "The secondary log starts as a copy of the database's log file. The next time the database opens, it copies the whole log file to data/secondary.bin on the secondary log's storage before it starts - on a large database that can take a long time, and the database is not available until the copy is done.",
                                StepsIntro = "To make the copy yourself instead, at a time that suits you:",
                                Steps = [
                                    "Turn the setting on and save it without reopening the database.",
                                    "Stop the database, from the Databases page or the dashboard.",
                                    "Copy the newest log file in the data folder of the database's storage - data/db.NNNNNNNN.bin, the one with the highest number - to data/secondary.bin on the storage set as \"Secondary log copy\" under IO assignments (the database's own storage when none is set). The Files page can copy between storages, or use any file tool.",
                                    "Start the database. It finds data/secondary.bin and appends to it rather than copying the log again.",
                                ],
                                Note = "Copy only while the database is stopped, and only the newest log file: a copy that differs from the log in use is not detected, and the secondary log would miss transactions.",
                                ConfirmLabel = "Turn on",
                            },
                        },
                    ],
                },
                new() {
                    Id = "history",
                    Title = "History",
                    Help = "The change history: who changed what and when, read from the database's log files in the background into a time index of its own (indexes/history on the index storage) - where each change is and what sort it was, never a value. It is shown under Activity › History and in applications such as a CMS. It follows the log a few seconds behind and puts nothing on the write path. With the secondary log on it is read from there, so it reaches back across truncations; otherwise it reaches as far back as the log files kept.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.History.Enabled", Label = "Record change history", Applies = SettingApplies.Live,
                            Help = "Off by default. Turned on, the reader builds the history index from the log files there are, in the background, then follows the log. Turned off, it stops and holds nothing in memory; the index stays on disk until it is rebuilt.",
                        },
                        new() {
                            Path = "LocalSettings.History.TypesByDefault", Label = "Types that say nothing", Applies = SettingApplies.Live,
                            Help = "Whether a type is in history when neither its code, the types it inherits from nor a model change says (the Change history switch of a type in the data model editor). A type put in shows its earlier changes once the history index is rebuilt.",
                        },
                        new() {
                            Path = "LocalSettings.History.BuildSpeed", Label = "First build speed", Applies = SettingApplies.Live,
                            Help = "How hard the reader works while it builds the index from what the log holds: Low takes a quarter of one core and of the disk's reads, Medium half, High all of one core. Following the log afterwards costs next to nothing whatever it is.",
                        },
                    ],
                },
                new() {
                    Id = "truncate",
                    Title = "Log truncation",
                    Help = "The transaction log holds every change ever made, so it only grows. Truncating rewrites it as the current state plus what came after, reclaiming the space - and giving up the history before that point, including the ability to revert into it.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.AutoTruncate", Label = "Truncate automatically", Applies = SettingApplies.Live,
                            Help = "Off, the log grows until someone truncates it from the Storage section. Take a backup first if the history matters - truncation is not reversible.",
                        },
                        new() {
                            Path = "LocalSettings.AutoTruncateIntervalInMinutes", Label = "Truncate interval", Unit = "minutes", Applies = SettingApplies.Live,
                            Help = "The soonest a truncation may run again. It rewrites the whole log, so it is deliberately infrequent and waits for a quiet moment.",
                        },
                        new() {
                            Path = "LocalSettings.AutoTruncateActionCountLowerLimit", Label = "Minimum actions", Unit = "actions", Applies = SettingApplies.Live,
                            Help = "A truncation is due once this many actions can go, or once the redundant share below is reached, whichever comes first. A large log reaches this count long before the share; a small one may never reach it.",
                        },
                        new() {
                            Path = "LocalSettings.AutoTruncateRedundantPercentageLimit", Label = "Redundant share", Unit = "%", Applies = SettingApplies.Live,
                            Help = "A truncation is also due once this much of the log can go, whatever the count above: a deleted or replaced node or relation leaves its remove and the add before it. The rewrite costs the whole log, so this is how much of it a truncation must reclaim. 0 turns it off.",
                        },
                        new() {
                            Path = "LocalSettings.AutoTruncateDeleteOldFileOnSuccess", Label = "Delete the old log", Applies = SettingApplies.Live,
                            Help = "Removes the pre-truncation log once the new one is verified. Off keeps it on disk as a safety net, which means truncation frees no space until you delete it yourself.",
                        },
                    ],
                },
                new() {
                    Id = "tasks",
                    Title = "Background tasks",
                    Help = "The queue behind deferred work: text indexing, embedding, file conversion and anything your own code queues.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.AutoDequeTasks", Label = "Run queued tasks",
                            Help = "Off, tasks pile up unprocessed - text stops becoming searchable and conversions never run. Worth turning off only on a node that should queue work for another to do.",
                        },
                        new() {
                            Path = "LocalSettings.TaskQueueSpeed", Label = "Speed", StaysHere = true, Unit = "%", Applies = SettingApplies.Live,
                            Help = "How eagerly background work is started, 0 to 100 - the Speed slider on the Tasks page, which saves here. The queues start batches in rounds: higher means longer rounds (1 s at 0, 9.1 s at 90, 10 s at 100), shorter pauses between them (5.1 s at 0, 0.6 s at 90, 0.1 s at 100), and carrying on while the database is busier - a round is skipped above 4 × speed² writes a second, so at 0 any write at all holds the queues back. A batch that has started always runs to the end, and 0 does not stop the queues: turn off Run queued tasks for that.",
                        },
                        new() {
                            Path = "LocalSettings.PersistedQueueStoreEngine", Label = "Queue engine",
                            Help = "Where queued tasks live. Native survives a restart, so work in flight is picked up again. Memory loses the queue when the process stops.",
                        },
                    ],
                },
                new() {
                    Id = "task-concurrency",
                    Title = "Batches at once",
                    Help = "How many batches of one kind of task run at the same time. Each kind runs as many as its code asks for: semantic indexing four at once, since it mostly waits for the AI service; "
                        + "text indexing one at a time, since its work is done under the database's write lock anyway; log rewrites and backups always one at a time; and a kind your own code adds one at a time unless it says otherwise. "
                        + "An entry here sets the number for one kind. Two indexing batches never work on the same node at once, whatever the number, and a change applies to the next batch that starts. The Tasks page shows the numbers in force.",
                    List = new() {
                        Path = "LocalSettings.TaskConcurrency",
                        ItemName = "task type",
                        StaysHere = true,
                        LabelField = "TaskType",
                        EmptyHelp = "No kind of task is set here, so each runs as many batches at once as its code asks for.",
                        Fields = [
                            new() {
                                Path = "TaskType", Label = "Task type", Picker = "taskTypes", Applies = SettingApplies.Live,
                                Help = "The kind of task the number is for. The list holds the kinds this database runs and can run side by side; a log rewrite is left out, since it never runs beside another.",
                            },
                            new() {
                                Path = "MaxConcurrency", Label = "Batches at once", StaysHere = true, Placeholder = "default", Applies = SettingApplies.Live,
                                Help = "More runs a backlog down faster where the work waits on something outside the database, like the AI service - which may start refusing requests when asked too often, and is then retried. Empty leaves the number to the task type itself.",
                            },
                            new() {
                                Path = "Id", Label = "Entry id", ReadOnly = true,
                                Help = "Identifies this entry in the settings file so this page can edit and remove it. Generated when the entry is added, and nothing else refers to it.",
                            },
                        ],
                    },
                },
                new() {
                    Id = "schedules",
                    Title = "Scheduled jobs",
                    Help = "Jobs run at set intervals: the database's own maintenance - backups, log truncation, snapshots - and any job the application registers. "
                        + "A run goes through the task queue, so nothing runs while Run queued tasks is off. Changes apply at once, without a reopen. "
                        + "The Scheduler page under Tasks shows when each runs next and how its last runs went, and can start one by hand.",
                    List = new() {
                        Path = "LocalSettings.Schedules",
                        ItemName = "schedule",
                        LabelField = "Job",
                        EmptyHelp = "Nothing is scheduled, so no job runs unless someone starts it.",
                        Fields = [
                            new() {
                                Path = "Job", Label = "Job", Picker = "jobs", AllowCustom = true, Applies = SettingApplies.Live,
                                Help = "The job to run. The list holds the jobs this database has registered; a job the application registers while the database opens may only be listed once it is open.",
                            },
                            new() {
                                Path = "Name", Label = "Name", Placeholder = "the job's name", Applies = SettingApplies.Live,
                                Help = "What the schedule is called on the Scheduler page and in the log. Worth setting when one job has two schedules, like a daily and a weekly backup.",
                            },
                            new() {
                                Path = "Argument", Label = "Argument", Placeholder = "none", Applies = SettingApplies.Live,
                                Help = "Handed to the job when it runs. What it means is the job's own business: the backup job takes keep and truncate, for instance. The Scheduler page shows what each job takes.",
                            },
                            new() {
                                Path = "Enabled", Label = "Enabled", Applies = SettingApplies.Live,
                                Help = "Off keeps the schedule without running it. Turned on again, it waits for its next time rather than catching up on the runs it skipped.",
                            },
                            new() {
                                Path = "Every", Label = "Every", Applies = SettingApplies.Live,
                                Help = "How many of the unit below from one run to the next: 15 and Minutes runs every quarter of an hour. Every other day, week or month is counted from a fixed point in the calendar, not from when the server started.",
                            },
                            new() {
                                Path = "Unit", Label = "Unit", Applies = SettingApplies.Live,
                                Help = "Seconds, minutes and hours repeat through the day; days, weeks and months run once, at the time of day below.",
                            },
                            new() {
                                Path = "At", Label = "Time of day", Placeholder = "00:00", Applies = SettingApplies.Live,
                                Help = "As HH:mm. For days, weeks and months, when the run starts. For seconds, minutes and hours, the first run of the day, which the rest follow: every 2 hours from 01:00 runs at 01:00, 03:00, 05:00 and so on.",
                            },
                            new() {
                                Path = "Until", Label = "Until", Placeholder = "midnight", Applies = SettingApplies.Live,
                                VisibleWhen = new() { Path = "Unit", Values = ["Seconds", "Minutes", "Hours"] },
                                Help = "The latest time of day a run may start, as HH:mm. Every 15 minutes from 08:00 until 18:00 keeps the runs to the working day.",
                            },
                            new() {
                                Path = "Days", Label = "Days", Placeholder = "every day", Applies = SettingApplies.Live,
                                VisibleWhen = new() { Path = "Unit", Values = ["Seconds", "Minutes", "Hours", "Days", "Weeks"] },
                                Suggestions = [
                                    new() { Value = "Mon-Fri", Hint = "working days" },
                                    new() { Value = "Sat,Sun", Hint = "weekends" },
                                    new() { Value = "Mon", Hint = "a weekly run" },
                                ],
                                Help = "The days of the week it runs on, separated by commas or as a range: Mon,Wed,Fri or Mon-Fri. Empty is every day; a weekly schedule without days runs on Mondays.",
                            },
                            new() {
                                Path = "DayOfMonth", Label = "Day of the month", Placeholder = "1", Applies = SettingApplies.Live,
                                VisibleWhen = new() { Path = "Unit", Values = ["Months"] },
                                Help = "1 to 31. A month without that day runs on its last day, so 31 runs on the last day of every month.",
                            },
                            new() {
                                Path = "TimeZone", Label = "Time zone", Placeholder = "the server's own", Applies = SettingApplies.Live,
                                Suggestions = [
                                    new() { Value = "UTC", Hint = "no summer time" },
                                    new() { Value = "Europe/Oslo" },
                                    new() { Value = "Europe/London" },
                                    new() { Value = "America/New_York" },
                                ],
                                Help = "The clock the times are on, as an IANA id like Europe/Oslo. A run at 02:00 stays at 02:00 across summer time. Empty uses the server's own time zone - which on a cloud host is usually UTC.",
                            },
                            new() {
                                Path = "RunMissed", Label = "Run missed runs", Applies = SettingApplies.Live,
                                Help = "A run that fell due while the database was closed runs once as soon as it is open again, however many were missed. Off, they are skipped and the schedule waits for its next time.",
                            },
                            new() {
                                Path = "Id", Label = "Schedule id", ReadOnly = true,
                                Help = "Identifies the schedule in the settings file, so this page can edit and remove it, and keys what the scheduler remembers about it - when it last ran.",
                            },
                        ],
                    },
                },
            ],
        },
        new() {
            Id = "diagnostics", Title = "Diagnostics", Icon = "diagnostics",
            Groups = [
                new() {
                    Id = "diagnostics",
                    Title = "Diagnostics",
                    Help = "How loudly this database complains, and what it does about damaged files.",
                    Settings = [
                        new() {
                            Path = "LocalSettings.WriteSystemLogConsole", Label = "Write system log to console", StaysHere = true, Applies = SettingApplies.Live,
                            Help = "Mirrors the database's own log to standard output, where the host's logging picks it up. Useful in containers; noisy in a console application.",
                        },
                        new() {
                            Path = "LocalSettings.ThrowOnBadLogFile", Label = "Fail on a damaged transaction log",
                            Help = "Normally a truncated tail - the usual result of a power cut - is logged and the database opens with everything before it. Turning this on refuses to open instead, so nothing proceeds on partial data.",
                        },
                        new() {
                            Path = "LocalSettings.ThrowOnBadStateFile", Label = "Fail on a damaged snapshot",
                            Help = "A damaged snapshot is normally discarded and the state rebuilt from the log, which is slower but correct. Turning this on refuses to open, which is for diagnosing why snapshots are being corrupted.",
                        },
                    ],
                },
            ],
        },
    ];
}
