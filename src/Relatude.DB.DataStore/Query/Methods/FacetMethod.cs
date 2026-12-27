using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Query.Data;
using Relatude.DB.Query.Expressions;

namespace Relatude.DB.Query.Methods;
public class FacetMethod : IExpression {
    readonly IExpression _input;
    readonly Dictionary<Guid, Facets> _given;
    readonly Dictionary<Guid, Facets> _selected;
    readonly Datamodel _dm;
    public FacetMethod(IExpression input, IEnumerable<string> propertyNameOrId, Datamodel dm) {
        _input = input;
        _given = new();
        _selected = new();
        _dm = dm;
        foreach (var idString in propertyNameOrId) {
            AddFacet(idString);
        }
    }
    readonly FacetDiscovery _discovery = new();
    public void AddFacetsOfType(Guid typeId, bool includeDescendants = false, int maxDistinctValues = 0) => _discovery.Scopes.Add(new(typeId, includeDescendants, maxDistinctValues));
    public void AddFacetsOfResult(int maxDistinctValues = 0) => _discovery.Scopes.Add(new(null, false, maxDistinctValues));
    public void OnlyNamedFacets() { _discovery.Scopes.Clear(); _discovery.OnlyNamed = true; }
    public void ExcludeFacet(Guid propertyId) => _discovery.Excluded.Add(propertyId);
    public void ExcludeFacet(string idString) => ExcludeFacet(_dm.GetPropertyGuid(idString));
    public void AddFacet(string idString) {
        AddFacet(_dm.GetPropertyGuid(idString));
    }
    public void AddFacet(Guid propertyId) {
        if (!_given.ContainsKey(propertyId) && _dm.Properties.TryGetValue(propertyId, out var property)) {
            _given.Add(propertyId, new Facets(property));
        }
    }
    public void AddValueFacet(string idString) {
        AddValueFacet(_dm.GetPropertyGuid(idString));
    }
    public void AddValueFacet(string idString, object value) {
        AddValueFacet(_dm.GetPropertyGuid(idString), value);
    }
    public void AddValueFacet(Guid propertyId, object value) {
        AddValueFacet(propertyId);
        _given[propertyId].Values.Add(new FacetValue(value));
    }
    public void AddValueFacet(Guid propertyId) {
        if (!_given.ContainsKey(propertyId) && _dm.Properties.TryGetValue(propertyId, out var property)) {
            _given.Add(propertyId, new Facets(property, false));
        }
    }
    public void AddRangeFacet(string idString) {
        AddRangeFacet(_dm.GetPropertyGuid(idString));
    }
    public void AddRangeFacet(string idString, object from, object to) {
        AddRangeFacet(_dm.GetPropertyGuid(idString), from, to);
    }
    public void AddRangeFacet(Guid propertyId, object from, object to) {
        AddRangeFacet(propertyId);
        _given[propertyId].Values.Add(new FacetValue(from, to, null));
    }
    public void AddRangeFacet(Guid propertyId) {
        if (!_given.ContainsKey(propertyId) && _dm.Properties.TryGetValue(propertyId, out var property)) {
            _given.Add(propertyId, new Facets(property, true));
        }
    }
    void setFacetValue(Guid propId, bool rangeValue, FacetValue facetValue) {
        if (_selected.TryGetValue(propId, out var facets)) {
            facets.AddValue(facetValue);
        } else {
            var facetValues = new List<FacetValue>() { facetValue };
            var property = _dm.Properties[propId];
            facets = new Facets(property, rangeValue, facetValues);
            _selected.Add(propId, facets);
        }
    }
    public void SetFacetValue(Guid propertyId, object value) {
        var fv = new FacetValue(value);
        setFacetValue(propertyId, false, fv);
    }
    public void SetFacetValue(string propertyIdString, object value) {
        SetFacetValue(_dm.GetPropertyGuid(propertyIdString), value);
    }
    public void SetFacetRangeValue(Guid propertyId, object from, object to, bool toInclusive = true) {
        var fv = new FacetValue(from, to, null) { ToInclusive = toInclusive };
        setFacetValue(propertyId, true, fv);
    }
    public void SetFacetRangeValue(string propertyIdString, object from, object to, bool toInclusive = true) {
        SetFacetRangeValue(_dm.GetPropertyGuid(propertyIdString), from, to, toInclusive);
    }
    public void SetFacetMissingValue(Guid propertyId) { // selects the missing-value bucket (nodes without a value)
        setFacetValue(propertyId, false, new FacetValue(null));
    }
    public void SetFacetMissingValue(string propertyIdString) {
        SetFacetMissingValue(_dm.GetPropertyGuid(propertyIdString));
    }
    public void SetFacetOptions(Guid propertyId, int maxValues, int minCount, bool includeMissing, bool sortByCount, int rangeCount) {
        AddFacet(propertyId);
        var facets = _given[propertyId];
        facets.MaxValues = maxValues;
        facets.MinCount = minCount;
        facets.IncludeMissing = includeMissing;
        facets.SortByCount = sortByCount;
        if (rangeCount > 0) facets.RangeCount = rangeCount;
    }
    public void SetFacetOptions(string propertyIdString, int maxValues, int minCount, bool includeMissing, bool sortByCount, int rangeCount) {
        SetFacetOptions(_dm.GetPropertyGuid(propertyIdString), maxValues, minCount, includeMissing, sortByCount, rangeCount);
    }
    int _pageIndex = 0;
    int? _pageSize = null; // null = no paging; 0 would page the result down to nothing
    public void SetPaging(int pageIndex, int pageSize) {
        _pageIndex = pageIndex;
        _pageSize = pageSize;
    }
    public object Evaluate(IVariables vars) {
        var set = _input.Evaluate(vars);
        if (set is not IFacetSource facetSource) throw new Exception("Collection does not implement " + nameof(IFacetSource));
        // selection marking happens inside EvaluateFacetsAndFilter (before counting); re-applying it
        // here would re-run matching on the counted result and must not be done
        var facets = facetSource.EvaluateFacetsAndFilter(_given, _selected, _discovery, out var newSource, _pageIndex, _pageSize, vars.Context);
        return new FacetQueryResultData(facets, facetSource.TotalCount, newSource, _dm);
    }
    /// <summary>
    /// The nodes the selection leaves, with no buckets built or counted. This is what a clause
    /// chained onto the facet clause (Pivot) evaluates against.
    /// </summary>
    public IStoreNodeDataCollection EvaluateSelection(IVariables vars) {
        var set = _input.Evaluate(vars);
        if (set is not IFacetSource facetSource) throw new Exception("Collection does not implement " + nameof(IFacetSource));
        return facetSource.FilterBySelection(_given, _selected, vars.Context);
    }
    override public string ToString() => _input + ".Facets(...)";
}
