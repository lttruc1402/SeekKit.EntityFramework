using Microsoft.Extensions.Logging;

namespace SeekKit.EntityFramework.Tests.Integration;

/// <summary><c>WithTokenScope</c> and <see cref="SeekOptionsBase.NonUniqueSort"/> end to end.</summary>
public sealed class TokenScopeAndUniqueSortTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ShopContext _db;
    private readonly List<string> _warnings = [];

    public TokenScopeAndUniqueSortTests()
    {
        _connection.Open();
        _db = new ShopContext(new DbContextOptionsBuilder<ShopContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _db.Lines.AddRange(Enumerable.Range(1, 20).Select(i => new Line
        {
            OrderId = i % 4, LineNo = i, Score = i % 3, Sku = $"S{i:D2}", MaybeSku = $"M{i:D2}",
        }));
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    public sealed class Line
    {
        public int     OrderId  { get; set; }
        public int     LineNo   { get; set; }
        public int     Score    { get; set; }
        public string  Sku      { get; set; } = "";
        public string? MaybeSku { get; set; }
    }

    public sealed record LineDto(int OrderId, int LineNo, int Score);

    public sealed record NoKeyDto(int Score, int OrderId);

    private sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
    {
        public DbSet<Line> Lines => Set<Line>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Line>(e =>
            {
                e.HasKey(l => new { l.OrderId, l.LineNo });
                e.HasIndex(l => l.Sku).IsUnique();
                e.HasIndex(l => l.MaybeSku).IsUnique();
            });
    }

    private ISeekFactory Factory(SeekNonUniqueSortBehavior? behavior)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(new ListLoggerFactory(_warnings));
        services.AddSeekKit(o =>
        {
            o.Strategy = DatabaseStrategy.ForSqlite();
            if (behavior is { } value)
                o.NonUniqueSort = value;
        });
        return services.BuildServiceProvider().GetRequiredService<ISeekFactory>();
    }

    private static async Task<List<int>> Walk(Func<string?, ValueTask<SeekResult<Line>>> page)
    {
        var seen = new List<int>();
        string? token = null;
        do
        {
            var result = await page(token);
            seen.AddRange(result.Items.Select(l => l.LineNo));
            token = result.NextToken;
        } while (token is not null && seen.Count < 100);
        return seen;
    }

    // ── Non-unique sort ───────────────────────────────────────────────────────

    [Theory, InlineData(false), InlineData(true)]
    public async Task AppendKey_ReturnsEveryRowOnce(bool descending)
    {
        var factory = Factory(SeekNonUniqueSortBehavior.AppendKey);

        var seen = await Walk(token =>
        {
            var builder = factory.CreateBuilder(_db.Lines.AsNoTracking()).WithRequest(new SeekRequest { Token = token, PageSize = 3 });
            return (descending ? builder.OrderByDescending(l => l.Score) : builder.OrderBy(l => l.Score)).ToSeekResultAsync();
        });

        Assert.Equal(20, seen.Count);
        Assert.Equal(20, seen.Distinct().Count());
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task AppendKey_WorksThroughSelect()
    {
        var factory = Factory(SeekNonUniqueSortBehavior.AppendKey);
        var seen = new List<int>();
        string? token = null;
        do
        {
            var page = await factory.CreateBuilder(_db.Lines.AsNoTracking())
                .WithRequest(new SeekRequest { Token = token, PageSize = 3 })
                .OrderBy(l => l.Score)
                .Select(q => q.Select(l => new LineDto(l.OrderId, l.LineNo, l.Score)))
                .ToSeekResultAsync();
            seen.AddRange(page.Items.Select(l => l.LineNo));
            token = page.NextToken;
        } while (token is not null && seen.Count < 100);

        Assert.Equal(20, seen.Count);
        Assert.Equal(20, seen.Distinct().Count());
    }

    [Fact]
    public async Task AppendKey_MissingFromTheProjection_SaysWhatToAdd()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Factory(SeekNonUniqueSortBehavior.AppendKey)
            .CreateBuilder(_db.Lines.AsNoTracking())
            .WithRequest(new SeekRequest { PageSize = 3 })
            .OrderBy(l => l.Score)
            .Select(q => q.Select(l => new NoKeyDto(l.Score, l.OrderId)))
            .ToSeekResultAsync());

        Assert.Contains("LineNo", ex.Message);
    }

    [Fact]
    public async Task Throw_NamesTheMissingKey()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Factory(SeekNonUniqueSortBehavior.Throw)
            .CreateBuilder(_db.Lines).OrderBy(l => l.Score).OrderBy(l => l.OrderId).ToSeekResultAsync());

        Assert.Contains("(LineNo)", ex.Message);
    }

    [Fact]
    public async Task UniqueSorts_AreLeftAlone()
    {
        var factory = Factory(SeekNonUniqueSortBehavior.Throw);

        await factory.CreateBuilder(_db.Lines).OrderBy(l => l.LineNo).OrderByDescending(l => l.OrderId).ToSeekResultAsync();
        await factory.CreateBuilder(_db.Lines.Where(l => l.Score > 0).AsNoTracking()).OrderBy(l => l.Sku).ToSeekResultAsync();

        // A unique index on a nullable column allows many NULLs.
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await factory
            .CreateBuilder(_db.Lines).OrderBy(l => l.MaybeSku).ToSeekResultAsync());
    }

    [Fact]
    public async Task QueryThatIsNotPlainlyAnEntity_IsLeftAlone()
    {
        var joined = _db.Lines.SelectMany(l => _db.Lines.Where(o => o.OrderId == l.OrderId));

        await Factory(SeekNonUniqueSortBehavior.Throw).CreateBuilder(joined).OrderBy(l => l.Score).ToSeekResultAsync();
    }

    [Fact]
    public async Task ByDefault_WarnsOncePerSort_AndChangesNothing()
    {
        var factory = Factory(behavior: null);

        for (int i = 0; i < 3; i++)
            await factory.CreateBuilder(_db.Lines).OrderBy(l => l.Score).ToSeekResultAsync();
        await factory.CreateBuilder(_db.Lines).OrderBy(l => l.Sku).ToSeekResultAsync();

        Assert.Contains("OrderId, LineNo", Assert.Single(_warnings));
    }

    // ── Token scope ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Scope_AcceptsItsOwnTokens_AndRejectsOthers()
    {
        var factory = Factory(SeekNonUniqueSortBehavior.Ignore);
        ValueTask<SeekResult<Line>> Page(string? token, params object?[] scope)
            => factory.CreateBuilder(_db.Lines).WithRequest(new SeekRequest { Token = token, PageSize = 3 })
                .OrderBy(l => l.Sku).WithTokenScope(scope).ToSeekResultAsync();

        var scoped   = await Page(null, 1, "shoes");
        var unscoped = await Page(null);

        Assert.Equal(3, (await Page(scoped.NextToken, 1, "shoes")).Items.Count());

        foreach (var attempt in new Func<ValueTask<SeekResult<Line>>>[]
        {
            () => Page(scoped.NextToken, 2, "shoes"),
            () => Page(scoped.NextToken),
            () => Page(unscoped.NextToken, 1, "shoes"),
        })
        {
            var ex = await Assert.ThrowsAsync<SeekTokenException>(async () => await attempt());
            Assert.Equal(SeekTokenError.ScopeMismatch, ex.Error);
        }
    }

    [Fact]
    public async Task Scope_CarriesThroughSelect()
    {
        var factory = Factory(SeekNonUniqueSortBehavior.Ignore);
        ValueTask<SeekResult<LineDto>> Page(string? token, int tenant)
            => factory.CreateBuilder(_db.Lines).WithRequest(new SeekRequest { Token = token, PageSize = 3 })
                .OrderBy(l => l.LineNo).WithTokenScope(tenant)
                .Select(q => q.Select(l => new LineDto(l.OrderId, l.LineNo, l.Score)))
                .ToSeekResultAsync();

        var first = await Page(null, 1);
        Assert.Equal(4, (await Page(first.NextToken, 1)).Items.First().LineNo);
        await Assert.ThrowsAsync<SeekTokenException>(async () => await Page(first.NextToken, 2));
    }

    private sealed class ListLoggerFactory(List<string> messages) : ILoggerFactory, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => messages.Add(formatter(state, exception));
    }
}
