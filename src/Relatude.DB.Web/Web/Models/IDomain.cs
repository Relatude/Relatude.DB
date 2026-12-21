using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
/// <summary>
/// A host a site is at, its primary domain or one of its secondary ones. Which site a request for "/" shows is found
/// by the request's host (<see cref="StartPages"/>).
/// </summary>
// which host is which site's is an administrator's to say: made and changed by them alone
[Node(Id = "191e550c-dd58-4b5c-b306-007a63bec444", HiddenInCms = true, Icon = "lucide:globe", DefaultEditAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
public interface IDomain : IItem {
    /// <summary>
    /// The host, such as "www.example.com", compared without case. With a port ("localhost:5053") the port must match
    /// too, else any port does.
    /// </summary>
    [StringProperty(Indexed = true)]
    string Host { get; set; }
    /// <summary>The site this is the primary domain of.</summary>
    RSitePrimaryDomain.PrimarySite PrimarySite { get; set; }
    /// <summary>The site this is a secondary domain of: a request for "/" here is sent to the site's primary domain.</summary>
    RSiteSecondaryDomains.SecondarySite SecondarySite { get; set; }
}

[Relation(Id = "99c80e75-23a6-8555-18b9-880067d53594")]
public class RSitePrimaryDomain : OneToOne<ISite, IDomain> {
    public class PrimarySite : OneFrom { }
    public class PrimaryDomain : OneTo { }
}

[Relation(Id = "de4bf65d-a301-d1d1-c1a1-4b38ce91afa7")]
public class RSiteSecondaryDomains : OneToMany<ISite, IDomain> {
    public class SecondarySite : One { }
    public class SecondaryDomains : Many { }
}
