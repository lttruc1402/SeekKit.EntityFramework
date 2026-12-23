using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;

namespace SeekKit.EntityFramework.Helpers;

/// <summary>Uses the EF Core model to tell whether a sort is unique.</summary>
internal static class EntityKeyFinder
{
    // Operators that return some of the rows of their source, each at most once. Anything
    // else (Select, Join, Concat, ...) may repeat rows or build new ones.
    private static readonly HashSet<string> RowPreservingOperators = new(StringComparer.Ordinal)
    {
        "Where", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Reverse",
        "Skip", "Take", "Distinct", "Include", "ThenInclude", "IgnoreAutoIncludes",
        "AsNoTracking", "AsNoTrackingWithIdentityResolution", "AsTracking",
        "AsSplitQuery", "AsSingleQuery", "TagWith", "TagWithCallSite", "IgnoreQueryFilters",
    };

    /// <summary>
    /// Returns the primary key members the sort lacks, or <see langword="null"/> when the sort
    /// is unique already or <paramref name="query"/> isn't a plain query over an entity with a key.
    /// </summary>
    public static MissingKey? FindMissingKey<T>(IQueryable<T> query, IReadOnlyList<ISortColumn<T>> columns)
    {
        if (FindEntityType(query.Expression) is not { } entityType
            || entityType.ClrType != typeof(T)
            || entityType.FindPrimaryKey() is not { } primaryKey)
            return null;

        var sorted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            if (UniqueSortGuard.DirectMember(column) is { } member)
                sorted.Add(member.Name);
        }

        bool unique = entityType.GetKeys().Any(key => key.Properties.All(p => sorted.Contains(p.Name)))
            // Most databases allow any number of NULLs in a unique index. (EF Core 11 can also
            // index a complex type's property, whose name says nothing about the entity's own.)
            || entityType.GetIndexes().Any(index => index.IsUnique
                && index.Properties.All(p => p is IProperty { IsNullable: false, DeclaringType: IEntityType }
                    && sorted.Contains(p.Name)));
        if (unique)
            return null;

        var missing = primaryKey.Properties.Where(p => !sorted.Contains(p.Name)).ToArray();
        var members = missing.Select(p => (MemberInfo?)p.PropertyInfo ?? p.FieldInfo).OfType<MemberInfo>().ToArray();

        return new MissingKey(
            members.Length == missing.Length ? members : null,
            string.Join(", ", missing.Select(p => p.Name)));
    }

    private static IEntityType? FindEntityType(Expression expression)
    {
        while (expression is MethodCallExpression { Object: null, Arguments.Count: > 0 } call
            && RowPreservingOperators.Contains(call.Method.Name))
            expression = call.Arguments[0];

#if NET8_0_OR_GREATER
        return (expression as EntityQueryRootExpression)?.EntityType;
#else
        return (expression as QueryRootExpression)?.EntityType;
#endif
    }
}
