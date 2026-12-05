using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Query.Expressions;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.Query.Data;

internal partial class NodeCollectionData : IStoreNodeDataCollection, IFacetSource {
    public IStoreNodeDataCollection FilterAsMuchAsPossibleUsingIndexes(Variables vars, IExpression orgFilter, out IExpression? remainingFilter) {
        if (canBeNative(vars, orgFilter, _nodeType)) {
            remainingFilter = null;
            var nativeFilter = getIndexExpression(vars, orgFilter, _def, _db);
            if (nativeFilter is not IBooleanNativeExpression exp) throw new Exception("Filter clause does not evaluate to a bool expression. ");
            return narrowedTo(exp.Filter(_ids, vars.Context));
        } else if (tryTakeIndexedPart(vars, orgFilter, out var indexed, out remainingFilter)) {
            var filteredIds = inOrderOf(_ids, indexed.Filter(_ids, vars.Context));
            return new NodeCollectionData(_db, _ctx, _metrics, filteredIds, _nodeType, _includeBranches) { _ordered = _ordered };
        } else {
            remainingFilter = orgFilter;
            // Console.WriteLine("Filter could not be converted to native expression: " + orgFilter.ToString());
            return this;
        }
    }
    // Of a top level &&: the conditions the indexes answer as the rows would, as one index expression, and the rest
    // for the rows. Not for a reader of drafts or of picked revisions, as the indexes hold what is published.
    bool tryTakeIndexedPart(Variables vars, IExpression filter, [MaybeNullWhen(false)] out IBooleanNativeExpression indexed, out IExpression? rest) {
        indexed = null;
        rest = null;
        if (_ctx.IncludeUnpublished || _ctx.SelectedRevisions != null) return false;
        var conditions = new List<IExpression>();
        addConditions(filter, conditions);
        if (conditions.Count < 2) return false;
        var forIndexes = new List<IBooleanNativeExpression>();
        var forRows = new List<IExpression>();
        foreach (var condition in conditions) {
            if (tryGetIndexExpression(vars, condition, out var native)) forIndexes.Add(native);
            else forRows.Add(condition);
        }
        if (forIndexes.Count == 0) return false;
        if (forIndexes.Count == 1) {
            indexed = forIndexes[0]; // an AND of one throws
        } else {
            var and = new AndNativeExpression();
            and.Expressions.AddRange(forIndexes);
            indexed = and;
        }
        rest = forRows.Count switch {
            0 => null,
            1 => forRows[0],
            _ => new OperatorExpression(forRows, [.. Enumerable.Repeat(Operator.And, forRows.Count - 1)], false),
        };
        return true;
    }
    static void addConditions(IExpression e, List<IExpression> conditions) {
        if (e is OperatorExpression op && (op.Operators.Count == 0 ? op.Expressions.Count == 1 : op.Operators.TrueForAll(o => o == Operator.And))) {
            foreach (var x in op.Expressions) addConditions(x, conditions);
        } else {
            conditions.Add(e);
        }
    }
    bool tryGetIndexExpression(Variables vars, IExpression condition, [MaybeNullWhen(false)] out IBooleanNativeExpression native) {
        native = null;
        if (!canBeNative(vars, condition, _nodeType)) return false;
        try {
            if (comparesAsRows(vars, condition)) native = getIndexExpression(vars, condition, _def, _db) as IBooleanNativeExpression;
        } catch (Exception) {
            // canBeNative says yes to more than can be built, a name that is no property for one: the rows answer it
        }
        return native != null;
    }
    // An index compares with the constant forced to the property's type, the rows with the constant as written
    // (a float's 0.1 is not a double's): a comparison leaves the rows only when both read it the same.
    bool comparesAsRows(Variables vars, IExpression e) {
        if (e is NotPrefixExpression not) return comparesAsRows(vars, not.Subject);
        if (e is not OperatorExpression op) return true;
        if (op.Operators.Count == 0 || op.Operators[0] is Operator.And or Operator.Or) return op.Expressions.TrueForAll(x => comparesAsRows(vars, x));
        var reference = op.Expressions[0] as PropertyReferenceExpression ?? (PropertyReferenceExpression)op.Expressions[1];
        var constant = (op.Expressions[0] as ConstantExpression ?? (ConstantExpression)op.Expressions[1]).Value;
        if (constant == null || !ReferenceEquals(reference.Evaluate(vars), this)) return false;
        if (!_nodeType.AllPropertiesByName.TryGetValue(reference.PropertyName, out var prop)) {
            if (op.Operators[0] is not (Operator.Equal or Operator.NotEqual)) return false;
            return reference.PropertyName == _nodeType.Model.NameOfPublicIdProperty ? constant is Guid
                : reference.PropertyName == _nodeType.Model.NameOfInternalIdProperty && constant is int;
        }
        if (prop.PropertyType == PropertyType.GeoCoordinate) return false; // an empty position is in no index
        if (prop.PropertyType is PropertyType.Integer or PropertyType.Long && tryNearestWhole(constant, long.MinValue, long.MaxValue, out _, out _)) return true;
        prop.ForceValueType(constant, out var changed);
        return !changed || (prop.PropertyType, constant) is (PropertyType.Long or PropertyType.Double or PropertyType.Decimal, int) or (PropertyType.Decimal, long);
    }
    // The ids of filtered in the order all has them: what filtering row by row leaves, and the indexes do not.
    static IdSet inOrderOf(IdSet all, IdSet filtered) {
        if (filtered.Count == all.Count) return all;
        if (filtered.Count < 2) return filtered;
        if (all.Bits != null) { // ascending
            if (filtered.Bits != null) return filtered;
            var sorted = filtered.Enumerate().ToArray(); // a copy: the set keeps its own array
            Array.Sort(sorted);
            return IdSet.UncachableSet(new FixedOrderedSet(sorted, sorted.Length));
        }
        var ordered = new List<int>(filtered.Count);
        foreach (var id in all.Enumerate()) if (filtered.Has(id)) ordered.Add(id);
        return IdSet.UncachableSet(new FixedOrderedSet(ordered, ordered.Count));
    }
    static bool canBeNative(Variables vars, IExpression exp, NodeType nodeType) {
        if (exp is OperatorExpression opExp && opExp.IsBooleanExpression) {
            if (opExp.Operators.Count == 0) { // parenthesized single expression
                return opExp.Expressions.Count == 1 && canBeNative(vars, opExp.Expressions[0], nodeType);
            }
            var operand = opExp.Operators[0];
            if (operand == Operator.Or || operand == Operator.And) {
                foreach (var e in opExp.Expressions) {
                    if (!canBeNative(vars, e, nodeType))
                        return false;
                }
                return true;
            }
            // comparison: getIndexExpression only supports exactly one property compared to one constant,
            // anything else (property vs property, chained comparisons, etc.) must fall back to row evaluation
            if (opExp.Expressions.Count != 2) return false;
            var c1 = opExp.Expressions[0];
            var c2 = opExp.Expressions[1];
            var propSide = (c1 as PropertyReferenceExpression) ?? (c2 as PropertyReferenceExpression);
            if (propSide == null || c1 is PropertyReferenceExpression && c2 is PropertyReferenceExpression) return false;
            if (c1 is not ConstantExpression && c2 is not ConstantExpression) return false;
            return canBeNative(vars, propSide, nodeType);
        } else if (exp is ConstantExpression) {
            return true;
        } else if (exp is PropertyReferenceExpression propEx) { // simplification: other expression like freetext search could be supported....
            if (nodeType.AllPropertiesByName.TryGetValue(propEx.PropertyName, out var prop)) {
                if (prop.Indexed) {
                    // Console.WriteLine("Property " + propEx.PropertyName + "  IS indexed");
                    return true;
                } else {
                    // Console.WriteLine("Property " + propEx.PropertyName + " is NOT indexed");
                    return false;
                }
            }
            return true;
        } else if (exp is MatchesSearchExpression matchesEx) {
            // a search has no row evaluation, so only claim it when an index can actually answer it.
            // note the word and semantic indexes are independent of the value index, hence no Indexed check
            if (nodeType.AllPropertiesByName.TryGetValue(matchesEx.PropertyName, out var prop)) {
                if (prop is StringProperty sp) return sp.IndexedByWords || sp.IndexedBySemantic;
            }
            return false;
        } else if (exp is RelationExpression) {
            return true;
        } else if (exp is RangeExpression rangeEx) {
            if (nodeType.AllPropertiesByName.TryGetValue(rangeEx.PropertyName, out var prop)) {
                if (prop is DateTimeProperty or DateTimeOffsetProperty) return prop.Indexed;
            }
            return false;
        } else if (exp is GeoWithinExpression geoEx) {
            if (nodeType.AllPropertiesByName.TryGetValue(geoEx.PropertyName, out var prop)) {
                if (prop is GeoCoordinateProperty) return prop.Indexed;
            }
            return false;
        } else if (exp is ContainsExpression containsEx) {
            // arrays need a per element index, strings need the value index to scan unique values;
            // everything else (non indexed properties, float and byte arrays) falls back to row evaluation
            if (nodeType.AllPropertiesByName.TryGetValue(containsEx.PropertyName, out var prop)) {
                if (prop is IArrayProperty or StringProperty) return prop.Indexed;
            }
            return false;
        } else if (exp is StartsWithExpression startsWithEx) {
            if (nodeType.AllPropertiesByName.TryGetValue(startsWithEx.PropertyName, out var prop)) {
                if (prop is StringProperty) return prop.Indexed;
            }
            return false;
        } else if (exp is NotPrefixExpression notPrefix) {
            return canBeNative(vars, notPrefix.Subject, nodeType);
        } else {
            return false;
        }
    }
    // the property a "x.Name.Method(..)" expression is called on, resolved against the collection
    // the lambda parameter is bound to (normally this collection... but could be other)
    static Property propertyOf(Variables vars, VariableReferenceExpression source, string propertyName) {
        if (source.Evaluate(vars) is not NodeCollectionData nc) throw new NotSupportedException();
        if (!nc._nodeType.AllPropertiesByName.TryGetValue(propertyName, out var prop))
            throw new NotSupportedException(propertyName + " is not a property of " + nc._nodeType.ToString());
        return prop;
    }
    static IExpression getIndexExpression(Variables vars, IExpression orgFilter, Definition def, DataStores.DataStoreLocal db) {
        if (orgFilter is OperatorExpression opExp && opExp.IsBooleanExpression) {
            if (opExp.Operators.Count == 0 && opExp.Expressions.Count == 1) { // parenthesized single expression
                return getIndexExpression(vars, opExp.Expressions[0], def, db);
            }
            var operand = opExp.Operators[0];
            IAndOrNativeExpression e;
            if (operand == Operator.Or || operand == Operator.And) {
                e = operand == Operator.Or ? new OrNativeExpression(def.Sets) : new AndNativeExpression();
                foreach (var exp in opExp.Expressions) {
                    e.Expressions.Add((IBooleanNativeExpression)getIndexExpression(vars, exp, def, db));
                }
                return e;
            } else {
                var op = operand switch {
                    Operator.Equal => IndexOperator.Equal,
                    Operator.NotEqual => IndexOperator.NotEqual,
                    Operator.Greater => IndexOperator.Greater,
                    Operator.Smaller => IndexOperator.Smaller,
                    Operator.SmallerOrEqual => IndexOperator.SmallerOrEqual,
                    Operator.GreaterOrEqual => IndexOperator.GreaterOrEqual,
                    _ => throw new NotSupportedException(),
                };
                var e1 = opExp.Expressions[0];
                var e2 = opExp.Expressions[1];
                PropertyReferenceExpression propEx;
                ConstantExpression constEx;
                if (e1 is PropertyReferenceExpression p1 && e2 is ConstantExpression c2) {
                    propEx = p1;
                    constEx = c2;
                } else if (e2 is PropertyReferenceExpression p2 && e1 is ConstantExpression c1) {
                    propEx = p2;
                    constEx = c1;
                    op = op switch { // constant was on the left, so flip the comparison to read property-vs-constant
                        IndexOperator.Greater => IndexOperator.Smaller,
                        IndexOperator.Smaller => IndexOperator.Greater,
                        IndexOperator.GreaterOrEqual => IndexOperator.SmallerOrEqual,
                        IndexOperator.SmallerOrEqual => IndexOperator.GreaterOrEqual,
                        _ => op,
                    };
                } else {
                    return orgFilter;
                }
                var collection = propEx.Evaluate(vars); // normally this collection... but could be other
                if (collection is not NodeCollectionData nc) throw new NotSupportedException();

                if (!nc._nodeType.AllPropertiesByName.TryGetValue(propEx.PropertyName, out var prop)) {
                    if (db.Datamodel.NodeTypes.TryGetValue(nc._nodeType.Id, out var nodeType)) {
                        if (nodeType.NameOfPublicIdProperty == propEx.PropertyName) {
                            if (!Guid.TryParse(constEx.Value?.ToString(), out var id)) throw new NotSupportedException("Id property can only be used with Guid constant");
                            int uid;
                            if (!db._guids.TryGetId(id, out uid)) uid = 0; // unknown id, so continue with 0, should result in no match
                            return new OperatorExpressionNativeIdProperty(uid, op, def.Sets);
                        }
                        if (nodeType.NameOfInternalIdProperty == propEx.PropertyName) {
                            if (!int.TryParse(constEx.Value?.ToString(), out var uid)) throw new Exception("InternalId property can only be used with int constant");
                            return new OperatorExpressionNativeIdProperty(uid, op, def.Sets);
                        }
                    }
                    throw new NotSupportedException(propEx.PropertyName + " is not a property of " + nc._nodeType.ToString());
                }
                switch (prop.PropertyType) {
                    case PropertyType.Boolean:
                        return new OperatorExpressionNativeBooleanProperty((BooleanProperty)prop, (bool)constEx.Value!, op);
                    case PropertyType.Integer:
                        if (tryNearestWhole(constEx.Value, int.MinValue, int.MaxValue, out var nearestInt, out var sideOfInt)) {
                            if (settledByItsSide(op, sideOfInt)) return new ConstantBooleanNativeExpression(op == IndexOperator.NotEqual);
                            return new OperatorExpressionNativeIntegerProperty((IntegerProperty)prop, (int)nearestInt, towardsNearest(op, sideOfInt));
                        }
                        var integerValue = IntegerPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeIntegerProperty((IntegerProperty)prop, integerValue, op);
                    case PropertyType.Float:
                        var floatValue = FloatPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeFloatProperty((FloatProperty)prop, floatValue, op);
                    case PropertyType.Double:
                        var doubleValue = DoublePropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeDoubleProperty((DoubleProperty)prop, doubleValue, op);
                    case PropertyType.String:
                        return new OperatorExpressionNativeStringProperty((StringProperty)prop, (string)constEx.Value!, op);
                    case PropertyType.DateTime:
                        var dateTimeValue = DateTimePropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeDateTimeProperty((DateTimeProperty)prop, dateTimeValue, op);
                    case PropertyType.TimeSpan:
                        var timeSpanValue = TimeSpanPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeTimeSpanProperty((TimeSpanProperty)prop, timeSpanValue, op);
                    case PropertyType.DateTimeOffset:
                        var dateTimeOffsetValue = DateTimeOffsetPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeDateTimeOffsetProperty((DateTimeOffsetProperty)prop, dateTimeOffsetValue, op);
                    case PropertyType.Long:
                        if (tryNearestWhole(constEx.Value, long.MinValue, long.MaxValue, out var nearestLong, out var sideOfLong)) {
                            if (settledByItsSide(op, sideOfLong)) return new ConstantBooleanNativeExpression(op == IndexOperator.NotEqual);
                            return new OperatorExpressionNativeLongProperty((LongProperty)prop, nearestLong, towardsNearest(op, sideOfLong));
                        }
                        var longValue = LongPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeLongProperty((LongProperty)prop, longValue, op);
                    case PropertyType.Decimal:
                        var decimalValue = DecimalPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeDecimalProperty((DecimalProperty)prop, decimalValue, op);
                    case PropertyType.Guid:
                        var guidValue = GuidPropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeGuidProperty((GuidProperty)prop, guidValue, op);
                    case PropertyType.GeoCoordinate:
                        var geoValue = GeoCoordinatePropertyModel.ForceValueType(constEx.Value!, out _);
                        return new OperatorExpressionNativeGeoCoordinateProperty((GeoCoordinateProperty)prop, def.Sets, geoValue, op);
                    case PropertyType.Any:
                    case PropertyType.Relation:
                    default: throw new NotSupportedException();
                }
            }
        } else if (orgFilter is ConstantExpression consExp) {
            if (consExp.Value is bool boolValue) return new ConstantBooleanNativeExpression(boolValue); // filter fully folded to a constant, eg. Where(c => 2 + 2 == 4)
            return consExp;
        } else if (orgFilter is VariableReferenceExpression varExp) {
            return varExp;
        } else if (orgFilter is RelationExpression relExp) {
            var collection = relExp.SourceObject.Evaluate(vars); // normally this collection... but could be other
            if (collection is not NodeCollectionData nc) throw new NotSupportedException();
            var (directions, relations) = relExp.GetRelationInfo(nc._nodeType.Id, db.Datamodel);
            if (db._guids.TryGetId(relExp.GetTo(db), out var id)) {
                var rel = new Relation[relations.Length];
                for (var i = 0; i < relations.Length; i++) rel[i] = db._definition.Relations[relations[i]];
                return new MethodExpressionNativeRelation(def.Sets, directions, rel, id, relExp.Method);
            } else { // unknown id
                return relExp.Method switch {
                    RelQuestion.Relates => new ConstantBooleanNativeExpression(false),
                    _ => throw new NotSupportedException(),
                };
            }
        } else if (orgFilter is MatchesSearchExpression matchesEx) {
            var prop = propertyOf(vars, matchesEx.SourceObject, matchesEx.PropertyName);
            if (prop is not StringProperty strProp)
                throw new NotSupportedException(matchesEx.PropertyName + " is not a string property, so MatchesSearch is not supported");
            return new MethodExpressionNativeMatchesSearch(strProp, def.Sets, db, matchesEx);
        } else if (orgFilter is NotPrefixExpression notPrefix) {
            var exp = (IBooleanNativeExpression)getIndexExpression(vars, notPrefix.Subject, def, db);
            return new OperatorExpressionNativeNotPrefix(def.Sets, exp);
        } else if (orgFilter is PropertyReferenceExpression propEx) {
            var collection = propEx.Evaluate(vars); // normally this collection... but could be other
            if (collection is not NodeCollectionData nc) throw new NotSupportedException();
            if (!nc._nodeType.AllPropertiesByName.TryGetValue(propEx.PropertyName, out var prop)) {
                throw new NotSupportedException(propEx.PropertyName + " is not a property of " + nc._nodeType.ToString());
            }
            if (prop is not BooleanProperty boolProp) {
                throw new NotSupportedException(propEx.PropertyName + " is not a boolean value type");
            }
            return new OperatorExpressionNativeBooleanProperty(boolProp, true, IndexOperator.Equal);
        } else if (orgFilter is RangeExpression rangeEx) {
            var collection = rangeEx.SourceObject.Evaluate(vars); // normally this collection... but could be other
            if (collection is not NodeCollectionData nc) throw new NotSupportedException();
            if (!nc._nodeType.AllPropertiesByName.TryGetValue(rangeEx.PropertyName, out var prop)) {
                throw new NotSupportedException(rangeEx.PropertyName + " is not a property of " + nc._nodeType.ToString());
            }
            if (prop is not IValueProperty vProp)
                throw new NotSupportedException(rangeEx.PropertyName + " does not support range queries");
            return new MethodExpressionNativeRange(vProp, rangeEx.From, rangeEx.To);
        } else if (orgFilter is GeoWithinExpression geoEx) {
            var collection = geoEx.SourceObject.Evaluate(vars); // normally this collection... but could be other
            if (collection is not NodeCollectionData nc) throw new NotSupportedException();
            if (!nc._nodeType.AllPropertiesByName.TryGetValue(geoEx.PropertyName, out var prop)) {
                throw new NotSupportedException(geoEx.PropertyName + " is not a property of " + nc._nodeType.ToString());
            }
            if (prop is not GeoCoordinateProperty geoProp)
                throw new NotSupportedException(geoEx.PropertyName + " is not a GeoCoordinate property");
            return new MethodExpressionNativeGeoWithin(geoProp, def.Sets, geoEx.Center, geoEx.Meters);
        } else if (orgFilter is ContainsExpression containsEx) {
            var prop = propertyOf(vars, containsEx.SourceObject, containsEx.PropertyName);
            if (prop is StringProperty strProp) // substring, as in C#
                return new MethodExpressionNativeStringContains(strProp, def.Sets, containsEx.SubstringValue);
            if (prop is not IArrayProperty arrayProp)
                throw new NotSupportedException(containsEx.PropertyName + " is neither a string nor an array property with a per element index, so Contains cannot be answered from the index");
            return new MethodExpressionNativeContains(arrayProp, prop.CodeName, containsEx.Value);
        } else if (orgFilter is StartsWithExpression startsWithEx) {
            var prop = propertyOf(vars, startsWithEx.SourceObject, startsWithEx.PropertyName);
            if (prop is not StringProperty strProp)
                throw new NotSupportedException(startsWithEx.PropertyName + " is not a string property, so StartsWith is not supported");
            return new MethodExpressionNativeStringStartsWith(strProp, def.Sets, startsWithEx.Prefix);
        } else {
            throw new NotImplementedException();
        }
    }
    // A whole-number property asked about a number its type cannot hold (Count < 1.5, Count > 3 000 000 000): the
    // value of the type nearest the constant and the side of it that value is on. Forcing the constant to the type
    // moves the bound: 1.5 becomes 1.
    static bool tryNearestWhole(object? constant, long min, long max, out long nearest, out int side) {
        nearest = 0;
        side = 0;
        switch (constant) {
            case int or long or short or byte or sbyte or ushort or uint:
                nearest = Convert.ToInt64(constant);
                break;
            case decimal m:
                var wholeDecimal = decimal.Truncate(m);
                if (wholeDecimal > long.MaxValue) { nearest = max; side = -1; return true; }
                if (wholeDecimal < long.MinValue) { nearest = min; side = 1; return true; }
                nearest = (long)wholeDecimal;
                side = wholeDecimal.CompareTo(m);
                break;
            case double or float:
                var d = Convert.ToDouble(constant);
                if (double.IsNaN(d)) return false;
                if (d >= 9223372036854775808d) { nearest = max; side = -1; return true; }
                if (d < -9223372036854775808d) { nearest = min; side = 1; return true; }
                var whole = Math.Truncate(d);
                nearest = (long)whole;
                side = whole.CompareTo(d);
                break;
            default:
                return false;
        }
        if (nearest > max) { nearest = max; side = -1; } else if (nearest < min) { nearest = min; side = 1; }
        return true;
    }
    // no value of the type equals a constant the nearest one lies beside
    static bool settledByItsSide(IndexOperator op, int side) => side != 0 && op is IndexOperator.Equal or IndexOperator.NotEqual;
    // the comparison with the nearest value that answers as the one with the constant: side is where nearest lies of it
    static IndexOperator towardsNearest(IndexOperator op, int side) => side == 0 ? op : op switch {
        IndexOperator.Smaller or IndexOperator.SmallerOrEqual => side < 0 ? IndexOperator.SmallerOrEqual : IndexOperator.Smaller,
        IndexOperator.Greater or IndexOperator.GreaterOrEqual => side < 0 ? IndexOperator.Greater : IndexOperator.GreaterOrEqual,
        _ => op,
    };
    public IStoreNodeDataCollection FilterByTypes(Guid[] types, bool includeDescendants) {
        var newIds = _def.Sets.WhereTypes(_ids, types.Select(t => _def.GetAllIdsForTypeNoAccessControl(t, includeDescendants)).ToArray());
        // access control not needed, as we are filtering down ( _ids is already filtered by access control )
        return narrowedTo(newIds);
    }
}