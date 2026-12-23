using System.Reflection;
using MongoDB.Bson.Serialization;

namespace SeekKit.MongoDB.Builders;

/// <summary>Tells whether a sort over documents ends in <c>_id</c>.</summary>
internal static class DocumentKeyFinder
{
    // Operators and stages that return some of the documents of their source, each at most
    // once, with _id intact.
    private static readonly HashSet<string> RowPreservingOperators = new(StringComparer.Ordinal)
    {
        "Where", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Skip", "Take", "Distinct",
    };

    private static readonly HashSet<string> RowPreservingStages = new(StringComparer.Ordinal)
    {
        "$match", "$sort", "$skip", "$limit", "$lookup", "$addFields", "$set", "$geoNear", "$search",
    };

    public static MissingKey? FindMissingKey<T>(IQueryable<T> query, IReadOnlyList<ISortColumn<T>> columns)
    {
        var expression = query.Expression;
        while (expression is MethodCallExpression { Object: null, Arguments.Count: > 0 } call
            && RowPreservingOperators.Contains(call.Method.Name))
            expression = call.Arguments[0];

        return expression is ConstantExpression ? FindMissingKey(columns) : null;
    }

    public static MissingKey? FindMissingKey<T>(IAggregateFluent<T> aggregate, IReadOnlyList<ISortColumn<T>> columns)
        => aggregate.Stages.All(stage => RowPreservingStages.Contains(stage.OperatorName))
            ? FindMissingKey(columns)
            : null;

    /// <summary>For a plain find, whose results are always documents of the collection.</summary>
    public static MissingKey? FindMissingKey<T>(IReadOnlyList<ISortColumn<T>> columns)
    {
        if (IdMember<T>.Value is not { } id || columns.Any(c => UniqueSortGuard.DirectMember(c)?.Name == id.Name))
            return null;

        return new MissingKey([id], id.Name);
    }

    /// <summary>The member of <typeparamref name="T"/> that is serialized as <c>_id</c>, if any.</summary>
    private static class IdMember<T>
    {
        // Lazy: the serializer must not be looked up before the application configured it.
        public static MemberInfo? Value => Lookup.Value;

        private static readonly Lazy<MemberInfo?> Lookup = new(static () =>
        {
            // Asked through the serializer rather than BsonClassMap, which would register a
            // class map for T as a side effect.
            if (BsonSerializer.LookupSerializer<T>() is not IBsonDocumentSerializer serializer)
                return null;

            return typeof(T)
                .GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m is PropertyInfo or FieldInfo)
                .FirstOrDefault(m => serializer.TryGetMemberSerializationInfo(m.Name, out var info) && info.ElementName == "_id");
        });
    }
}
