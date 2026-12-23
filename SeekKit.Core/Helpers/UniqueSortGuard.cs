namespace SeekKit.Core.Helpers;

/// <summary>
/// The key members a sort lacks to be unique, as found by a provider.
/// </summary>
/// <param name="Members">
/// The missing members, or <see langword="null"/> when the key has no CLR member to sort by
/// (an EF Core shadow property).
/// </param>
/// <param name="Names">Their names, for messages.</param>
internal sealed record MissingKey(IReadOnlyList<MemberInfo>? Members, string Names);

/// <summary>Applies <see cref="SeekOptionsBase.NonUniqueSort"/> to a builder about to run.</summary>
internal static class UniqueSortGuard
{
    /// <param name="builder">The builder; gains the key columns under <see cref="SeekNonUniqueSortBehavior.AppendKey"/>.</param>
    /// <param name="columns">Its sort columns.</param>
    /// <param name="findMissingKey">
    /// Asks the provider what is missing. Returns <see langword="null"/> when the sort is
    /// unique or nothing can be said about it.
    /// </param>
    /// <param name="log">Where warnings go, if anywhere.</param>
    public static void Apply<T>(
        SeekBuilderCore<T> builder,
        IReadOnlyList<ISortColumn<T>> columns,
        Func<IReadOnlyList<ISortColumn<T>>, MissingKey?> findMissingKey,
        NonUniqueSortLog? log)
    {
        var behavior = builder.Options.NonUniqueSort;

        // No columns: the pager reports that with a better message.
        if (behavior == SeekNonUniqueSortBehavior.Ignore || columns.Count == 0)
            return;

        // Nobody is listening: don't spend time looking.
        if (behavior == SeekNonUniqueSortBehavior.Warn && log is null)
            return;

        if (findMissingKey(columns) is not { } missing)
            return;

        if (behavior == SeekNonUniqueSortBehavior.Throw)
            throw new InvalidOperationException(Describe(columns, missing));

        if (behavior == SeekNonUniqueSortBehavior.AppendKey && missing.Members is not null)
        {
            // One direction throughout keeps PostgreSQL's row-value comparison possible.
            bool descending = columns[0].IsDescending;
            foreach (var member in missing.Members)
                builder.AppendSortColumn(AppendedKeyColumn.Create<T>(member, descending, columns));
            return;
        }

        log?.Warn(typeof(T), SeekSortSignature.Compute(columns), () => Describe(columns, missing));
    }

    /// <summary>
    /// The member a column sorts by when it is nothing but that member (<c>x =&gt; x.Id</c>),
    /// otherwise <see langword="null"/>: a function of a unique column need not be unique.
    /// </summary>
    public static MemberInfo? DirectMember<T>(ISortColumn<T> column)
    {
        var body = column.KeySelector.Body;

        // Boxing and T → T? keep distinct values distinct; a numeric conversion may not.
        if (body is UnaryExpression { NodeType: ExpressionType.Convert } convert
            && (convert.Type == typeof(object) || Nullable.GetUnderlyingType(convert.Type) == convert.Operand.Type))
            body = convert.Operand;

        return body is MemberExpression member && member.Expression == column.KeySelector.Parameters[0]
            ? member.Member
            : null;
    }

    private static string Describe<T>(IReadOnlyList<ISortColumn<T>> columns, MissingKey missing)
        => $"The sort of {typeof(T).Name} by {string.Join(", ", columns.Select(c => c.PropertyPath))} is not known to be " +
           "unique. Rows that tie with the last row of a page are skipped on the next one. " +
           $"End the sort with the key ({missing.Names}), or set NonUniqueSort to AppendKey to have SeekKit do it. " +
           "If the sort is unique in a way SeekKit can't see, set NonUniqueSort to Ignore for this query.";
}

/// <summary>Logs each non-unique sort once per process rather than once per request.</summary>
internal sealed class NonUniqueSortLog(Action<string> write)
{
    // Sorts are written in code, so there are few; the cap only bounds a pathological app.
    private const int MaxEntries = 1000;

    private readonly ConcurrentDictionary<(Type, string), bool> _seen = new();

    public void Warn(Type type, string sortSignature, Func<string> message)
    {
        if (_seen.Count < MaxEntries && _seen.TryAdd((type, sortSignature), true))
            write(message());
    }
}

/// <summary>Marks a sort column SeekKit added itself.</summary>
internal interface IAppendedKeyColumn { }

internal static class AppendedKeyColumn
{
    public static ISortColumn<T> Create<T>(MemberInfo member, bool descending, IReadOnlyList<ISortColumn<T>> declared)
    {
        // A declared column may have taken the name via resultPropertyName; '$' can't clash.
        var name = declared.Any(c => c.PropertyPath == member.Name) ? "$key." + member.Name : member.Name;

        return Columns<T>.Cache.GetOrAdd((member, name, descending), static key => Build<T>(key.Member, key.Name, key.Descending));
    }

    private static ISortColumn<T> Build<T>(MemberInfo member, string name, bool descending)
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        var body = Expression.MakeMemberAccess(parameter, member);

        return (ISortColumn<T>)Activator.CreateInstance(
            typeof(AppendedKeyColumn<,>).MakeGenericType(typeof(T), body.Type),
            name, Expression.Lambda(body, parameter), descending)!;
    }

    // Columns are immutable, so one instance serves every request.
    private static class Columns<T>
    {
        public static readonly ConcurrentDictionary<(MemberInfo Member, string Name, bool Descending), ISortColumn<T>> Cache = new();
    }
}

internal sealed class AppendedKeyColumn<T, TKey>(string name, Expression<Func<T, TKey>> keySelector, bool isDescending)
    : SortColumn<T, TKey>(name, keySelector, isDescending), IAppendedKeyColumn;
