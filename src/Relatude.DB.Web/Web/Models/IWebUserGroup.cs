using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web.Models;
// the id the engine derived from the type's first name, ICmsUserGroup: renamed ICMSUserGroup, it was given another, and
// every group stored before then was left with a type the datamodel did not have. Pinned to the first, so those groups
// have their type again; a rename or move keeps the data from now on
[Node(Id = "67a204d4-cd51-21a4-6b81-345c05091df9", Icon = "fluent-color:people-team-24", Title = "User group")]
[FormerName("Relatude.DB.CMS.Models.ICMSUserGroup")]
public interface IWebUserGroup : ISystemUserGroup {

}
