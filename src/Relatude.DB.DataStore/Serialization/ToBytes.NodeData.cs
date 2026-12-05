using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Serialization;

public static partial class ToBytes {
    public static void NodeData(INodeData n, Datamodel datamodel, Stream stream) { // Storing
        if (n is NodeData nd) {
            nodeDataHeader(nd, datamodel, NodeDataStorageVersions.NodeData, stream);
            nodeData(nd, datamodel, stream);
        } else if (n is NodeDataRevisions ndMeta) {
            nodeDataHeader(ndMeta, datamodel, NodeDataStorageVersions.RevisionContainer, stream);
            nodeDataRevisions(ndMeta, datamodel, stream);
        } else if (n is NodeDataWithRelations ndRel) {
            throw new NotImplementedException("Serialization of NodeDataWithRelations is not implemented yet. ");
        } else {
            throw new NotSupportedException("Node data of type " + n.GetType().FullName + " does not support serialization. ");
        }
    }
    static void nodeDataHeader(INodeData nodeData, Datamodel datamodel, NodeDataStorageVersions version, Stream stream) {
        // Header, Id and format version
        stream.WriteGuid(nodeData.Id); // using GUIDs for IDs to ensure consistency accross DB instances
        stream.WriteUInt(0); // indicating newer format version, so legacy readers can skip
        stream.WriteInt((int)version);

        // Node data core data
        stream.WriteUInt((uint)nodeData.__Id); // internal int ID, stored to ensure consistency. But can change accross DB instances.
        stream.WriteGuid(nodeData.NodeType); // using GUIDs for types to ensure consistency accross DB instances
    }
    static void nodeData(INodeData nodeData, Datamodel datamodel, Stream stream) {

        stream.WriteDateTime(nodeData.CreatedUtc); // could be needed dropped, but saves little space
        stream.WriteDateTime(nodeData.ChangedUtc); // needed for sync scenarios
        stream.WriteStringOrNull(null); // the display name nodes once had: kept so the format stays as it was
        stream.WriteStringOrNull(nodeData.Address);

        // Node data meta
        stream.WriteByteArray(IInnerNodeMeta.ToBytes(nodeData.Meta));

        // Node data properties
        if (nodeData is NodeDataAbstract { TypedValues: { HasValuesBeside: false } typed } && datamodel.ValueFactories is { } factories
            && factories.TryGetValue(nodeData.NodeType, out var factory) && ReferenceEquals(factory.Shape, typed.Shape)) {
            typedValues(typed, factory, datamodel, stream);
            return;
        }
        var allPossibleProps = datamodel.NodeTypes[nodeData.NodeType].AllProperties;
        List<KeyValuePair<PropertyModel, object>> propsToStore = new(nodeData.ValueCount);
        foreach (var kv in nodeData.Values) {
            if (allPossibleProps.TryGetValue(kv.PropertyId, out var prop) && prop.PropertyType != PropertyType.Relation) {
                // only props that are part of datamodel and not relations
                propsToStore.Add(new(prop, kv.Value));
            }
        }
        stream.WriteInt(propsToStore.Count);
        foreach (var p in propsToStore) {
            var bytes = serializePropertyValue(p.Value, p.Key.PropertyType, datamodel);
            stream.WriteGuid(p.Key.Id);// prop ID
            stream.WriteUInt((uint)p.Key.PropertyType);// prop type
            stream.WriteByteArray(bytes); // data
        }

    }
    // each field as serializePropertyValue writes its value, without boxing a number or decoding the index text
    static void typedValues(TypedValues values, TypedValuesFactory factory, Datamodel datamodel, Stream stream) {
        var kinds = factory.Shape.Kinds;
        stream.WriteInt(values.Count);
        for (var slot = 0; slot < kinds.Length; slot++) {
            if (!values.Has(slot)) continue;
            var property = factory.Properties[slot];
            stream.WriteGuid(property.Id);
            stream.WriteUInt((uint)property.PropertyType);
            switch (kinds[slot]) {
                case ValueKind.Bool: stream.WriteInt(1); stream.WriteByte(values.GetBool(slot) ? (byte)1 : (byte)0); break;
                case ValueKind.Int32: stream.WriteInt(4); stream.WriteInt(values.GetInt32(slot)); break;
                case ValueKind.Int64: stream.WriteInt(8); stream.WriteLong(values.GetInt64(slot)); break;
                case ValueKind.Double: stream.WriteInt(8); stream.WriteLong(BitConverter.DoubleToInt64Bits(values.GetDouble(slot))); break;
                case ValueKind.Single: stream.WriteInt(4); stream.WriteInt(BitConverter.SingleToInt32Bits(values.GetSingle(slot))); break;
                case ValueKind.Guid: stream.WriteInt(16); stream.WriteGuid(values.GetGuid(slot)); break;
                case ValueKind.DateTime: stream.WriteInt(8); stream.WriteLong(values.GetDateTime(slot).Ticks); break;
                case ValueKind.TimeSpan: stream.WriteInt(8); stream.WriteLong(values.GetTimeSpan(slot).Ticks); break;
                case ValueKind.Decimal: stream.WriteByteArray(DecimalPropertyModel.ToBytes(values.GetDecimal(slot))); break;
                case ValueKind.DateTimeOffset: stream.WriteByteArray(DateTimeOffsetPropertyModel.GetBytes(values.GetDateTimeOffset(slot))); break;
                case ValueKind.GeoCoordinate: stream.WriteByteArray(GeoCoordinatePropertyModel.GetBytes(values.GetGeoCoordinate(slot))); break;
                case ValueKind.Utf8: stream.WriteByteArray((byte[])values.GetObject(slot)!); break;
                default: stream.WriteByteArray(serializePropertyValue(values.GetObject(slot)!, property.PropertyType, datamodel)); break;
            }
        }
    }
    static void nodeDataRevisions(NodeDataRevisions n, Datamodel datamodel, Stream stream) {
        stream.WriteInt(n.Revisions.Length);
        foreach (var rev in n.Revisions) {
            nodeDataRevision(rev, datamodel, stream);
        }
    }
    static void nodeDataRevision(NodeDataRevision version, Datamodel datamodel, Stream stream) {
        stream.WriteGuid(version.RevisionId);
        nodeData(version, datamodel, stream);
    }
    static byte[] serializePropertyValue(object value, PropertyType propType, Datamodel datamodel) {
        return propType switch {
            PropertyType.Integer => BitConverter.GetBytes((int)value),
            PropertyType.Guid => ((Guid)value).ToByteArray(),
            PropertyType.String => RelatudeDBGlobals.Encoding.GetBytes((string)value),
            PropertyType.DateTime => BitConverter.GetBytes(((DateTime)value).Ticks),
            PropertyType.DateTimeOffset => DateTimeOffsetPropertyModel.GetBytes((DateTimeOffset)value),
            PropertyType.Boolean => BitConverter.GetBytes((bool)value),
            PropertyType.Decimal => DecimalPropertyModel.ToBytes((decimal)value),
            PropertyType.Long => BitConverter.GetBytes((long)value),
            PropertyType.ByteArray => (byte[])value,
            PropertyType.FloatArray => FloatArrayPropertyModel.GetBytes((float[])value),
            PropertyType.TimeSpan => BitConverter.GetBytes(((TimeSpan)value).Ticks),
            PropertyType.Double => BitConverter.GetBytes((double)value),
            PropertyType.Float => BitConverter.GetBytes((float)value),
            PropertyType.StringArray => StringArrayPropertyModel.GetBytes((string[])value),
            PropertyType.GuidArray => GuidArrayPropertyModel.GetBytes((Guid[])value),
            PropertyType.References => GuidArrayPropertyModel.GetBytes((Guid[])value),
            PropertyType.EnumArray => EnumArrayPropertyModel.GetBytes((int[])value),
            PropertyType.GeoCoordinate => GeoCoordinatePropertyModel.GetBytes((GeoCoordinate)value),
            PropertyType.File => FilePropertyModel.GetBytes((FileValue)value),
            PropertyType.Password => PasswordPropertyModel.GetBytes((PasswordValue)value),
            PropertyType.Embedded => innerNodesPropertyModelGetBytes((IInnerNodeDataMap)value, datamodel),
            PropertyType.Reference => ((Guid)value).ToByteArray(),
            _ => throw new NotSupportedException("Writing property type " + propType + " is not supported. "),
        };
    }
    public const int innerNodesPropertyModelGetBytes_VERSION = 1;
    static byte[] innerNodesPropertyModelGetBytes(IInnerNodeDataMap value, Datamodel datamodel) {
        using var main = new MemoryStream();
        main.WriteInt(innerNodesPropertyModelGetBytes_VERSION);
        main.WriteInt(value.Count);
        main.WriteInt(value.Count);  // twice, just as a sanity check on read
        foreach (var item in value) {
            // split each node into a byte array, so in case one fails to read we can skip it on read ( further optimization possible... )
            using var sub = new MemoryStream();
            NodeData(item, datamodel, sub);
            var nodesBytes = sub.ToArray();
            main.WriteByteArray(nodesBytes);
        }
        return main.ToArray();
    }

}

