using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// Settings of the whole installation, one node of it in a database: the site "/" shows when there are several and the
/// request's host is none of their domains (<see cref="StartPages"/>). No page of its own, in no language and with no
/// versions: an editing interface shows it as a plain form.
/// </summary>
[Node(Id = "649dc521-7079-d260-3245-5de276ccf69d", HiddenInCms = true, Icon = "lucide:server-cog", NoPreview = true, NoCultures = true, NoRevisions = true,
    DefaultEditAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")] // an administrator's alone to change
public interface IInstallation : IItem {
    /// <summary>The site of a request for "/" whose host is no site's domain, when there are several sites.</summary>
    Reference<ISite> DefaultSite { get; set; }
    /// <summary>
    /// Words left out of the text index and of searches, a language a line: "en: the, and". A line naming no language
    /// is every language's. The database is given them when this is saved (<see cref="InstallationSearchWords"/>).
    /// </summary>
    [StringProperty(StringType = StringValueType.MultiLineText, DefaultValue = InstallationSearchWords.DefaultStopWords, TextLines = 4, Title = "Search: stop words", ExcludeFromTextIndex = true)]
    string SearchStopWords { get; set; }
    /// <summary>
    /// Words a search looks for in place of the ones typed, a rule a line: "bike, bicycle" has either find both,
    /// "colour => color" has the first look for the second.
    /// </summary>
    [StringProperty(StringType = StringValueType.MultiLineText, TextLines = 4, Title = "Search: word replacements", ExcludeFromTextIndex = true)]
    string SearchReplacements { get; set; }
    /// <summary>
    /// How a voice says words, a word a line: "SQL = sequel", "en: tomato = /təˈmeɪtoʊ/" (<see cref="Voice.Pronunciations"/>).
    /// The database is given them when this is saved.
    /// </summary>
    [StringProperty(StringType = StringValueType.MultiLineText, TextLines = 4, Title = "Voice: how words are said", ExcludeFromTextIndex = true)]
    string Pronunciations { get; set; }
}
