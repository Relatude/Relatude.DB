using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
namespace Relatude.DB.Native.Models;

// Every property below pins its id explicitly. Without it the id is derived from the node type id and
// the member name, so renaming a property would silently give it a new id and orphan the values already
// stored - and the engine looks some of these ids up by constant (NativeModelStore).

// IId, IMeta and IName are what other types are made of, never a node's type: abstract

[Node(Id = "38796991-1c9b-4718-bc95-33281ab1beae", Abstract = true)]
public interface IId {
    public Guid Id { get; set; }
}
[Node(Id = "43d71b39-09e7-497c-9095-60e9623806ea", Abstract = true)]
public interface IMeta {
    public NodeMeta Meta { get; }
}
// a node's name: the one property lists show, sort and search by, across every type that has a name (NodeName)
[Node(Id = "643071df-8b38-4ad2-9940-aae8282f032e", Abstract = true)]
public interface IName{
    [StringProperty(Id = NodeConstants.NamePropertyIdString, Indexed = true)]
    public string Name { get; set; }
}

// who the users are is the administrators' alone, and so for every type inheriting from this one that says nothing else:
// code that shows or changes a user for someone else, as a user's own details, reads and writes as an administrator
[Node(Id = NodeConstants.BaseUserIdString, HiddenInCms = true, TextIndex = BoolValue.False, SemanticIndex = BoolValue.False,
    DefaultReadAccess = NodeConstants.UserGroupAdminsString, DefaultEditViewAccess = NodeConstants.UserGroupAdminsString,
    DefaultEditAccess = NodeConstants.UserGroupAdminsString, DefaultPublishAccess = NodeConstants.UserGroupAdminsString)]
public interface ISystemUser: IId, IName {    
    [IntegerProperty(Id = NodeConstants.NativeUserPropertyUserTypeString)]
    SystemUserType UserType { get; set; }
    [RelationProperty(Id = NodeConstants.NativeUserPropertyMembershipsString)]
    UsersToGroups.Groups Memberships { get; }
}
[Node(Id = NodeConstants.BaseUserGroupIdString, HiddenInCms = true, TextIndex = BoolValue.False, SemanticIndex = BoolValue.False)]
[FormerProperty(NodeConstants.NativeUserGroupPropertyGroupNameString, nameof(IName.Name))]
public interface ISystemUserGroup : IId, IName {
    [RelationProperty(Id = NodeConstants.NativeUserGroupPropertyUserMembersString)]
    UsersToGroups.Users UserMembers { get; }
    [RelationProperty(Id = NodeConstants.NativeUserGroupPropertyGroupMembershipsString)]
    GroupsToGroups.Memberships GroupMemberships { get; }
    [RelationProperty(Id = NodeConstants.NativeUserGroupPropertyGroupMembersString)]
    GroupsToGroups.Members GroupMembers { get; }
}
[Node(Id = NodeConstants.BaseCollectionIdString, TextIndex = BoolValue.False, SemanticIndex = BoolValue.False)]
public interface ISystemCollection : IId, IName {
    [RelationProperty(Id = NodeConstants.NativeCollectionPropertyCulturesString)]
    CollectionsToCultures.Cultures Cultures { get; }
    // The groups the nodes in the collection take for a right when they name none of their own and their type names
    // none: before the database's default. Empty names nothing. Only an administrator writes them.
    [GuidProperty(Id = NodeConstants.NativeCollectionPropertyDefaultReadAccessString, GuidType = GuidValueType.UserGroup, Title = "Default read access", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid DefaultReadAccess { get; set; }
    [GuidProperty(Id = NodeConstants.NativeCollectionPropertyDefaultEditViewAccessString, GuidType = GuidValueType.UserGroup, Title = "Default edit view access", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid DefaultEditViewAccess { get; set; }
    [GuidProperty(Id = NodeConstants.NativeCollectionPropertyDefaultEditAccessString, GuidType = GuidValueType.UserGroup, Title = "Default edit access", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid DefaultEditAccess { get; set; }
    [GuidProperty(Id = NodeConstants.NativeCollectionPropertyDefaultPublishAccessString, GuidType = GuidValueType.UserGroup, Title = "Default publish access", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid DefaultPublishAccess { get; set; }
    // The cultures in the collection's own order: a reader of a node in the collection who falls back to another
    // culture gets the first of these the node is published in. Empty is the installation's order.
    [GuidArrayProperty(Id = NodeConstants.NativeCollectionPropertyCultureOrderString, Title = "Language order", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
    Guid[] CultureOrder { get; set; }
}
[Node(Id = NodeConstants.BaseCultureIdString, HiddenInCms = true, TextIndex = BoolValue.False, SemanticIndex = BoolValue.False)]
[FormerProperty(NodeConstants.NativeCulturePropertyEnglishNameString, nameof(IName.Name))]
public interface ISystemCulture : IId, IName {    
    [StringProperty(Id = NodeConstants.NativeCulturePropertyCultureCodeString, UniqueValues = true)]
    string CultureCode { get; set; }
    [StringProperty(Id = NodeConstants.NativeCulturePropertyNativeNameString)]
    string NativeName { get; set; }
    [RelationProperty(Id = NodeConstants.NativeCulturePropertyCollectionsString)]
    CollectionsToCultures.Collections Collections { get; }
    // Its place among the cultures when a reader falls back to another one, lowest first. Cultures given none (0)
    // come after those that are, in the order they were made in.
    [IntegerProperty(Id = NodeConstants.NativeCulturePropertyRankString, Title = "Order")]
    int Rank { get; set; }
}
// who is in which group decides what each may do, so memberships are the administrators' alone, also where a user may edit
// the user's own node or a group is open to others
[Relation(Id = NodeConstants.RelationUsersToGroupsString, WriteAccess = NodeConstants.UserGroupAdminsString)]
public class UsersToGroups : ManyToMany<ISystemUser, ISystemUserGroup> {
    public class Users : ManyFrom { }
    public class Groups : ManyTo { }
}
[Relation(Id = NodeConstants.RelationGroupsToGroupsString, DisallowCircularReferences = true, WriteAccess = NodeConstants.UserGroupAdminsString)]
public class GroupsToGroups : ManyToMany<ISystemUserGroup, ISystemUserGroup> {
    public class Memberships : ManyFrom { }
    public class Members : ManyTo { }
}
[Relation(Id = NodeConstants.RelationCollectionsToCulturesString)]
public class CollectionsToCultures : ManyToMany<ISystemCollection, ISystemCulture> {
    public class Collections : ManyFrom { }
    public class Cultures : ManyTo { }
}
[Exclude]
public class SystemCulture {
    public SystemCulture(Guid id, string code) {
        if (string.IsNullOrWhiteSpace(code)) {
            throw new ArgumentException("Culture code cannot be null or whitespace.", nameof(code));
        }
        if (id == Guid.Empty) {
            throw new ArgumentException("Id cannot be empty.", nameof(id));
        }
        Id = id;
        Code = code;
    }
    public Guid Id { get; }
    public string Code { get; }
}








