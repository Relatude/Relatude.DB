namespace Relatude.DB.Datamodels;

public static class NodeConstants {

    public static readonly Guid BaseNodeTypeId = new("ac6515ae-3ca5-43fa-8045-7a5a1bb11830");
    public static readonly Guid SystemTextIndexPropertyId = new("b835577e-84a2-4fa3-a850-44ab2112e6cf");
    public static readonly Guid SystemVectorIndexPropertyId = new("1e282f9f-3bd2-4230-abcb-f9e840145159");
    // The link index: the nodes and the URLs a version links to, in its references and in its HTML and Markdown,
    // made of the version's values by the text indexing task as its search text is
    public static readonly Guid SystemLinkNodesPropertyId = new("1195732d-a8b1-4ea5-bc0b-d7951e499c40");
    public static readonly Guid SystemLinkUrlsPropertyId = new("deb85ea2-b7db-4bf9-b694-f23b645de0dc");
    public static bool IsLinkIndexProperty(Guid propertyId) => propertyId == SystemLinkNodesPropertyId || propertyId == SystemLinkUrlsPropertyId;
    /// <summary>The properties the indexing tasks write, made of the node's other values: its search text, its vector and its links.</summary>
    public static bool IsIndexProperty(Guid propertyId) => propertyId == SystemTextIndexPropertyId || propertyId == SystemVectorIndexPropertyId || IsLinkIndexProperty(propertyId);

    public static readonly Guid SystemAddressPropertyId = new("57c752bf-e364-43e1-9163-d8ffea004bad");
    public static readonly Guid SystemAutoAddressPropertyId = new("cf885adf-1121-41d8-85e6-70c553345dd0");
    // A mirror: an inner node that holds this and nothing else shows the content of another node's embedded property,
    // named here as the node's id and then the property's. Read by INodeData.MirrorOf.
    public static readonly Guid SystemMirrorOfPropertyId = new("6d0f4f5e-2b7a-4c53-9a61-3e8f0b7c1d24");
    // c1ea2c8a-dbe8-4fa0-a020-ae05507305b6 was the display name's: never reuse it, old nodes may hold values under it

    /// <summary>
    /// The property that is a node's name: <c>IName.Name</c> (Relatude.DB.Native.Models). A type has a name when it
    /// inherits IName, and that one property is what lists show, sort and search by, across every type that has it.
    /// </summary>
    public const string NamePropertyIdString = "decb9830-0b7f-c9cb-69a6-fe2b24f7a647";
    public static readonly Guid NamePropertyId = new(NamePropertyIdString);

    // The node's own creation and change times (NodeMeta.CreatedUtc / ChangedUtc) as indexed system
    // properties of every node type. Their values are never stored among the node's values: the
    // engine indexes them from the node record itself, so every node can be filtered and sorted by
    // them whether or not its class maps a member to them.
    public static readonly Guid SystemCreatedUtcPropertyId = new("eff5e7b5-7830-4989-b6b6-a4cfe799f89d");
    public static readonly Guid SystemChangedUtcPropertyId = new("98859963-f477-4c3c-aa8b-2b81238a4689");
    public static bool IsNodeDateProperty(Guid propertyId) => propertyId == SystemCreatedUtcPropertyId || propertyId == SystemChangedUtcPropertyId;


    public static readonly Guid MasterAdminUserId = Guid.Parse("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF");

    public const string UserGroupAdminsString = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF"; // for attributes
    public static readonly Guid UserGroupAdmins = Guid.Parse(UserGroupAdminsString);
    public static readonly Guid UserGroupEveryone = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid UserGroupMember = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid UserGroupUnspecified = Guid.Empty;

    public static readonly string SystemTextIndexPropertyName = "_textIndex";
    public static readonly string SystemVectorIndexPropertyName = "_vectorIndex";
    public static readonly string SystemLinkNodesPropertyName = "_linkNodes";
    public static readonly string SystemLinkUrlsPropertyName = "_linkUrls";
    public static readonly string SystemAddressPropertyName = "_address";
    public static readonly string SystemAutoAddressPropertyName = "_autoAddress";
    public static readonly string SystemMirrorOfPropertyName = "_mirrorOf";
    public const string SystemCreatedUtcPropertyName = "_createdUtc";
    public const string SystemChangedUtcPropertyName = "_changedUtc";

    public const string BaseUserIdString = "243f1514-46c3-4106-9c6a-4a25fb39238b";
    public const string BaseUserGroupIdString = "afd3b9e4-7565-49ae-ac3b-ed20b5ccfe6a";
    public const string BaseCollectionIdString = "be94c359-2b08-4f58-b116-bb5fef89a5cc";
    public const string BaseCultureIdString = "f51d3f3a-08d4-4b56-a00b-464e037f0009";
    public static readonly Guid BaseUserId = new(BaseUserIdString);
    public static readonly Guid BaseUserGroupId = new(BaseUserGroupIdString);
    public static readonly Guid BaseCollectionId = new(BaseCollectionIdString);
    public static readonly Guid BaseCultureId = new(BaseCultureIdString);

    public const string RelationUsersToGroupsString = "f161bb73-5434-4dd4-a7b4-558a12412ca6";
    public const string RelationGroupsToGroupsString = "df8e846d-d3e5-41a1-806e-fcd8159d1396";
    public const string RelationCollectionsToCulturesString = "39f5e3e6-56d3-4d63-8703-1eb0b8e75861";
    public static readonly Guid RelationUsersToGroups = new(RelationUsersToGroupsString);
    public static readonly Guid RelationGroupsToGroups = new(RelationGroupsToGroupsString);
    public static readonly Guid RelationCollectionsToCultures = new(RelationCollectionsToCulturesString);

    // Property ids of the engine's own model (Relatude.DB.Native.Models). They are pinned with an
    // explicit Id on every property there, so renaming a property does not change its id and orphan
    // the stored values. The values are the ids the properties already had when they were generated
    // from the type and member name, so pinning them changes no existing data.
    public const string NativeUserPropertyUserTypeString = "4f64452a-7dbc-f83f-ade1-c265a040b423";
    public const string NativeUserPropertyMembershipsString = "d476891e-f1d0-f541-283c-4abf258da8bd";

    // a group's GroupName and a culture's EnglishName, read as their Name since both types have one ([FormerProperty])
    public const string NativeUserGroupPropertyGroupNameString = "49fd9384-5f68-6aca-9472-92640550e9e2";
    public const string NativeUserGroupPropertyUserMembersString = "c845e4b4-7e1d-1991-c922-25f00eb5a5a2";
    public const string NativeUserGroupPropertyGroupMembershipsString = "6cf54ce8-ed2c-c7db-15c6-406c5a8810e3";
    public const string NativeUserGroupPropertyGroupMembersString = "d5d61b7f-9d28-c98e-4128-d476a5e0fa25";

    public const string NativeCollectionPropertyCulturesString = "9f38e583-0c9e-6e95-a42f-ca2f0ca1fbc7";
    // the groups a collection names for the nodes in it (ISystemCollection): ids chosen, not derived from a name
    public const string NativeCollectionPropertyDefaultReadAccessString = "6ffbb1f7-74e5-4f6d-9a19-010c682db977";
    public const string NativeCollectionPropertyDefaultEditViewAccessString = "408258c8-81a0-4f4c-9124-139cd06f8b19";
    public const string NativeCollectionPropertyDefaultEditAccessString = "6eec719b-82bd-43d2-a786-c6791e824f14";
    public const string NativeCollectionPropertyDefaultPublishAccessString = "3ec42a2a-cda7-48fe-8c8d-f7357a80f85e";
    public const string NativeCollectionPropertyCultureOrderString = "9b0c5e6f-3a41-4d0e-8f52-6c1d7e2a4b83";

    public const string NativeCulturePropertyCultureCodeString = "f97c08b8-b851-fe8a-97cd-9b1dbec99f36";
    public const string NativeCulturePropertyNativeNameString = "bd210a8a-c007-1ff8-a807-050617ac98da";
    public const string NativeCulturePropertyEnglishNameString = "d9ddd7ab-5d21-f46e-2dea-dcd6d5abac97";
    public const string NativeCulturePropertyCollectionsString = "0f7523f9-ceac-32d1-8469-3ee204c91c05";
    public const string NativeCulturePropertyRankString = "5d2f8a17-64c9-4b3e-a0d1-7e9c3b5f1a26";

    public static readonly Guid NativeUserPropertyUserType = new(NativeUserPropertyUserTypeString);
    public static readonly Guid NativeCulturePropertyCultureCode = new(NativeCulturePropertyCultureCodeString);
    public static readonly Guid NativeCollectionPropertyDefaultReadAccess = new(NativeCollectionPropertyDefaultReadAccessString);
    public static readonly Guid NativeCollectionPropertyDefaultEditViewAccess = new(NativeCollectionPropertyDefaultEditViewAccessString);
    public static readonly Guid NativeCollectionPropertyDefaultEditAccess = new(NativeCollectionPropertyDefaultEditAccessString);
    public static readonly Guid NativeCollectionPropertyDefaultPublishAccess = new(NativeCollectionPropertyDefaultPublishAccessString);
    public static readonly Guid NativeCollectionPropertyCultureOrder = new(NativeCollectionPropertyCultureOrderString);
    public static readonly Guid NativeCulturePropertyRank = new(NativeCulturePropertyRankString);


}
