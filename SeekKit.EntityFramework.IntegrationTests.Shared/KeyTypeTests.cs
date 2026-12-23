using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using SeekKit.Core;
using SeekKit.Core.Models;
using SeekKit.EntityFramework.Builders;
using SeekKit.EntityFramework.Core;
using Xunit;

namespace SeekKit.EntityFramework.IntegrationTests.Shared;

public interface IKeyTypeFixture
{
    KeyTypeDbContext CreateKeyTypeContext();

    DatabaseStrategy Strategy { get; }
}

public enum Stage { Waiting, Active, Done, Archived }

public readonly record struct Code(int Value);

/// <summary>A row with a column of every sort key type C# has no <c>&gt;</c> operator for.</summary>
public sealed class KeyRow
{
    public int     Id         { get; set; }
    public bool    Flag       { get; set; }
    public bool?   MaybeFlag  { get; set; }
    public Stage   Stage      { get; set; }
    public Stage?  MaybeStage { get; set; }

    /// <summary>Stored as text, so the database orders it alphabetically, not by number.</summary>
    public Stage   StageText  { get; set; }
    public Code    Code       { get; set; }
    public Guid    Guid       { get; set; }
    public byte[]  Binary     { get; set; } = [];
}

public sealed class KeyTypeDbContext(DbContextOptions<KeyTypeDbContext> options) : DbContext(options)
{
    public const int RowCount = 40;

    public DbSet<KeyRow> Rows => Set<KeyRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<KeyRow>(e =>
        {
            e.ToTable("KeyRows");
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.StageText).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Code).HasConversion(new ValueConverter<Code, int>(c => c.Value, v => new Code(v)));
            e.Property(r => r.Binary).HasMaxLength(8);
        });
    }

    public async Task CreateAndSeedAsync()
    {
        // Not EnsureCreated: that does nothing in a database that already has other tables.
        var creator = this.GetService<IRelationalDatabaseCreator>();
        await creator.CreateTablesAsync();

        Rows.AddRange(Enumerable.Range(1, RowCount).Select(i => new KeyRow
        {
            Id         = i,
            Flag       = i % 3 == 0,
            MaybeFlag  = i % 4 == 0 ? null : i % 2 == 0,
            Stage      = (Stage)(i % 4),
            MaybeStage = i % 5 == 0 ? null : (Stage)(i % 3),
            StageText  = (Stage)(i * 7 % 4),
            Code       = new Code(i * 3 % 11),
            Guid       = new Guid(i * 7919 % 13, (short)(i % 5), 1, [(byte)(i % 3), 2, 3, 4, 5, 6, 7, 8]),
            Binary     = [(byte)(i * 50 % 256), (byte)i],
        }));
        await SaveChangesAsync();
        ChangeTracker.Clear();
    }
}

/// <summary>
/// Sorting by <c>bool</c>, enums (stored as numbers and as text), strongly-typed ids,
/// <c>Guid</c> and <c>byte[]</c>, with the database's own <c>ORDER BY</c> as the oracle.
/// </summary>
public abstract class KeyTypeTests
{
    private readonly IKeyTypeFixture _fixture;
    private readonly ISeekFactory _factory;

    protected KeyTypeTests(IKeyTypeFixture fixture)
    {
        _fixture = fixture;

        var services = new ServiceCollection();
        services.AddSeekKit(
            o => o.Strategy = fixture.Strategy,
            c => c.AddConverter<Code>(code => code.Value.ToString(), text => new Code(int.Parse(text!))));
        _factory = services.BuildServiceProvider().GetRequiredService<ISeekFactory>();
    }

    public static TheoryData<string, bool> Cases
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var strategy in new[] { "default", "union", "or" })
            {
                data.Add(strategy, false);
                data.Add(strategy, true);
            }
            return data;
        }
    }

    [Theory, MemberData(nameof(Cases))]
    public Task Bool(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.Flag);

    [Theory, MemberData(nameof(Cases))]
    public Task NullableBool(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.MaybeFlag);

    [Theory, MemberData(nameof(Cases))]
    public Task Enum(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.Stage);

    [Theory, MemberData(nameof(Cases))]
    public Task NullableEnum(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.MaybeStage);

    [Theory, MemberData(nameof(Cases))]
    public Task EnumStoredAsText(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.StageText);

    [Theory, MemberData(nameof(Cases))]
    public Task StronglyTypedId(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.Code);

    [Theory, MemberData(nameof(Cases))]
    public Task GuidKey(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.Guid);

    [Theory, MemberData(nameof(Cases))]
    public Task Binary(string strategy, bool descending) => AssertWalks(strategy, descending, r => r.Binary);

    /// <summary>
    /// The rows beyond a token are gone: the page is empty, and its way back returns exactly
    /// the page the token came from.
    /// </summary>
    [Theory, MemberData(nameof(Cases))]
    public async Task EmptyPage_LeadsBack(string strategy, bool descending)
    {
        await using var db = _fixture.CreateKeyTypeContext();

        ValueTask<SeekResult<KeyRow>> Page(IQueryable<KeyRow> rows, string? token)
            => Sort(Builder(rows, strategy).WithRequest(new SeekRequest { Token = token, PageSize = 5 }), r => r.MaybeStage, descending)
                .ToSeekResultAsync();

        var all    = db.Rows.AsNoTracking();
        var first  = await Page(all, null);
        var second = await Page(all, first.NextToken);

        var firstIds  = first.Items.Select(r => r.Id).ToArray();
        var secondIds = second.Items.Select(r => r.Id).ToArray();

        // Forward into nothing, then back.
        var onlyFirst = all.Where(r => firstIds.Contains(r.Id));
        var empty = await Page(onlyFirst, first.NextToken);
        Assert.Empty(empty.Items);
        Assert.Null(empty.NextToken);
        Assert.NotNull(empty.PreviousToken);
        var back = await Page(onlyFirst, empty.PreviousToken);
        Assert.Equal(firstIds, back.Items.Select(r => r.Id));

        // Backward into nothing, then forward.
        var onlySecond = all.Where(r => secondIds.Contains(r.Id));
        empty = await Page(onlySecond, second.PreviousToken);
        Assert.Empty(empty.Items);
        Assert.Null(empty.PreviousToken);
        Assert.NotNull(empty.NextToken);
        back = await Page(onlySecond, empty.NextToken);
        Assert.Equal(secondIds, back.Items.Select(r => r.Id));
    }

    private ISeekBuilder<KeyRow> Builder(IQueryable<KeyRow> query, string strategy)
    {
        var builder = _factory.CreateBuilder(query);
        return strategy switch
        {
            "union" => builder.WithUnionAll(),
            "or"    => builder.WithOrPredicate(),
            _       => builder,
        };
    }

    private static ISeekBuilder<KeyRow> Sort<TKey>(ISeekBuilder<KeyRow> builder, Expression<Func<KeyRow, TKey>> key, bool descending)
        => descending
            ? builder.OrderByDescending(key).OrderByDescending(r => r.Id)
            : builder.OrderBy(key).OrderBy(r => r.Id);

    private async Task AssertWalks<TKey>(string strategy, bool descending, Expression<Func<KeyRow, TKey>> key)
    {
        await using var db = _fixture.CreateKeyTypeContext();

        var ordered = descending
            ? db.Rows.OrderByDescending(key).ThenByDescending(r => r.Id)
            : db.Rows.OrderBy(key).ThenBy(r => r.Id);
        var expected = await ordered.Select(r => r.Id).ToListAsync();
        Assert.Equal(KeyTypeDbContext.RowCount, expected.Count);

        ValueTask<SeekResult<KeyRow>> Page(string? token)
            => Sort(Builder(db.Rows.AsNoTracking(), strategy).WithRequest(new SeekRequest { Token = token, PageSize = 7 }), key, descending)
                .ToSeekResultAsync();

        var page = await Page(null);
        var forward = page.Items.Select(r => r.Id).ToList();
        while (page.NextToken is { } next && forward.Count <= expected.Count)
        {
            page = await Page(next);
            forward.AddRange(page.Items.Select(r => r.Id));
        }
        Assert.Equal(expected, forward);

        var backward = page.Items.Select(r => r.Id).ToList();
        while (page.PreviousToken is { } previous && backward.Count <= expected.Count)
        {
            page = await Page(previous);
            backward.InsertRange(0, page.Items.Select(r => r.Id));
        }
        Assert.Equal(expected, backward);
    }
}
