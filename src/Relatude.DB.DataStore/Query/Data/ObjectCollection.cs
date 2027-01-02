
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.Query.Data;

public class ObjectCollection : ICollectionData {
    public List<object?> Objects;
    public ObjectCollection() {
        Objects = new();
    }
    readonly int? _totalCount; // of what this is a part of
    ObjectCollection(List<object?> objects, int? totalCount = null, int pageIndex = 0, int? pageSize = null) {
        Objects = objects;
        _totalCount = totalCount;
        PageIndex = pageIndex;
        PageSize = pageSize;
    }
    public void Add(object? obj) {
        Objects.Add(obj);
    }
    public object Evaluate(IVariables vars) {
        throw new NotImplementedException();
    }
    public IEnumerable<object?> Values {
        get {
            foreach (var r in Objects) {
                yield return r;
            }
        }
    }
    public double DurationMs { get; set; }
    public int Count => Objects.Count;
    public int TotalCount => _totalCount ?? Objects.Count;
    public int PageIndex { get; set; }
    public int? PageSize { get; set; }
    public int PageIndexUsed => PageIndex;
    public int? PageSizeUsed => PageSize;
    public ICollectionData Filter(bool[] keep) =>
        new ObjectCollection(Objects.Where((o, index) => keep[index]).ToList());

    public static object DeSerialize(Datamodel datamodel, Stream stream) {
        throw new NotImplementedException();
    }
    public ICollectionData Page(int pageIndex, int pageSize) => new ObjectCollection([.. Objects.Skip(pageIndex * pageSize).Take(pageSize)], TotalCount, pageIndex, pageSize);
    /// <summary>The same objects, as made of a part of a larger collection.</summary>
    internal ObjectCollection AsMadeOf(ICollectionData part) => new(Objects, part.TotalCount, part.PageIndexUsed, part.PageSizeUsed);
    public PropertyType GetPropertyType(string name) {
        throw new NotImplementedException();
    }
    public ICollectionData ReOrder(IEnumerable<int> newPos) {
        var newObjects = new List<object?>(Count);
        foreach (var i in newPos) {
            newObjects.Add(Objects[i]);
        }
        return new ObjectCollection(newObjects, _totalCount);
    }
    public ICollectionData Take(int take) => new ObjectCollection([.. Objects.Take(take)], TotalCount, 0, take);
    public ICollectionData Skip(int skip) => new ObjectCollection([.. Objects.Skip(skip)], TotalCount);
}
