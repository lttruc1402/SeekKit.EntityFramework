namespace SeekKit.EntityFramework.Builders;

/// <summary>
/// EF Core implementation of the SeekKit builder. The keyset algorithm lives in
/// <see cref="SeekBuilderBase{T}"/> (SeekKit.Core); this class contributes the
/// EF-specific strategy resolution and async materialization.
/// </summary>
internal sealed class SeekBuilder<T> : SeekBuilderBase<T>, ISeekBuilder<T>
{
    private readonly SeekKitOptions _options;
    private readonly NonUniqueSortLog? _log;

    public SeekBuilder(IQueryable<T> query, ISeekSerializer seekSerializer, ISeekValueConverter valueConverter, SeekKitOptions options, NonUniqueSortLog? log = null)
        : base(query, seekSerializer, valueConverter, options)
    {
        _options = options;
        _log = log;
    }

    public ISeekBuilder<T> WithRequest(SeekRequest request)
    {
        SetRequest(request);
        return this;
    }

    public ISeekBuilder<T> WithTotalCount(bool include = true)
    {
        SetIncludeTotalCount(include);
        return this;
    }

    public ISeekBuilder<T> WithTokenScope(params object?[] values)
    {
        SetTokenScope(values);
        return this;
    }

    public ValueTask<SeekResult<T>> ToSeekResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureUniqueSort();
        return ExecuteAsync(cancellationToken);
    }

    public IAsyncEnumerable<SeekResult<T>> ToPagesAsync(CancellationToken cancellationToken = default)
    {
        EnsureUniqueSort();
        return ExecutePagesAsync(cancellationToken);
    }

    public IAsyncEnumerable<T> ToItemsAsync(CancellationToken cancellationToken = default)
    {
        EnsureUniqueSort();
        return ExecuteItemsAsync(cancellationToken);
    }

    private void EnsureUniqueSort()
        => UniqueSortGuard.Apply(this, SortColumns, columns => EntityKeyFinder.FindMissingKey(Query, columns), _log);

    public ISeekBuilder<T> OrderBy<TKey>(Expression<Func<T, TKey>> keySelector, string? resultPropertyName = null)
    {
        AddSortColumn(keySelector, isDescending: false, resultPropertyName);
        return this;
    }

    public ISeekBuilder<T> OrderByDescending<TKey>(Expression<Func<T, TKey>> keySelector, string? resultPropertyName = null)
    {
        AddSortColumn(keySelector, isDescending: true, resultPropertyName);
        return this;
    }

    public ISeekBuilder<T> WithStrategy(ISeekFilterStrategy strategy)
    {
        SetStrategy(strategy);
        return this;
    }

    public ISeekBuilder<T> WithTupleComparison()
    {
        if (_options.Strategy.DatabaseType == DatabaseType.PostgreSql)
            SetStrategy(new PostgreSqlTupleSeekStrategy(ValueConverter, FallbackStrategy.UnionAll));

        return this;
    }

    public ISeekBuilder<T> WithOrPredicate()
    {
        SetStrategy(new OrLogicSeekStrategy(ValueConverter));
        return this;
    }

    public ISeekBuilder<T> WithUnionAll()
    {
        SetStrategy(new UnionAllSeekStrategy(ValueConverter, FallbackStrategy.OrLogic));
        return this;
    }

    public ISeekBuilder<T, TResult> Select<TResult>(Func<IQueryable<T>, IQueryable<TResult>> transformer)
    {
        EnsureUniqueSort();
        return new SeekProjectionBuilder<T, TResult>(
            Query, SortColumns.ToArray(), ResolveStrategy(), transformer, Serializer, ValueConverter, Request, _options, IncludeTotalCount, TokenScope);
    }

    protected override ISeekFilterStrategy ResolveDefaultStrategy()
        => _options.Strategy.GetFilterStrategy(ValueConverter);

    protected override Task<List<T>> MaterializeAsync(IQueryable<T> query, CancellationToken cancellationToken)
        => query.ToListAsync(cancellationToken);

    protected override Task<long> LongCountAsync(IQueryable<T> query, CancellationToken cancellationToken)
        => query.LongCountAsync(cancellationToken);
}
