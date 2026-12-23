using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using SeekKit.Core;
using SeekKit.Core.Models;
using SeekKit.MongoDB.Builders;
using SeekKit.MongoDB.Core;
using Xunit;

namespace SeekKit.MongoDB.IntegrationTests;

/// <summary>
/// Sort keys C# has no <c>&gt;</c> operator for, the way back from an empty page, token
/// scopes, and appending <c>_id</c> — each across the three entry points.
/// </summary>
public sealed class KeyTypeAndScopeTests(MongoFixture fixture) : IntegrationTestBase(fixture)
{
    public enum Stage { Waiting, Active, Done, Archived }

    public sealed class Row
    {
        public ObjectId Id { get; set; }
        public int Seq { get; set; }
        public bool Flag { get; set; }
        public bool? MaybeFlag { get; set; }
        public Stage Stage { get; set; }
        public Stage? MaybeStage { get; set; }

        [BsonRepresentation(BsonType.String)]
        public Stage StageText { get; set; }

        public byte[] Binary { get; set; } = [];
    }

    public static TheoryData<string, bool> Cases => new()
    {
        { "queryable", false }, { "queryable", true },
        { "aggregate", false }, { "aggregate", true },
        { "find", false }, { "find", true },
    };

    private async Task<IMongoCollection<Row>> SeedAsync(string name)
    {
        await Fixture.Database.DropCollectionAsync(name);
        var col = Fixture.Database.GetCollection<Row>(name);
        await col.InsertManyAsync(Enumerable.Range(1, 40).Select(i => new Row
        {
            Id         = ObjectId.GenerateNewId(),
            Seq        = i,
            Flag       = i % 3 == 0,
            MaybeFlag  = i % 4 == 0 ? null : i % 2 == 0,
            Stage      = (Stage)(i % 4),
            MaybeStage = i % 5 == 0 ? null : (Stage)(i % 3),
            StageText  = (Stage)(i * 7 % 4),
            Binary     = [(byte)(i * 50 % 256), (byte)i],
        }));
        return col;
    }

    private static ISeekMongoBuilder<Row> Builder(ISeekMongoService seek, string origin, IMongoCollection<Row> col, FilterDefinition<Row>? filter = null)
    {
        filter ??= FilterDefinition<Row>.Empty;
        return origin switch
        {
            "queryable" => seek.CreateBuilder(col.AsQueryable().Where(r => filter.Inject())),
            "aggregate" => seek.CreateBuilder(col.Aggregate().Match(filter)),
            _           => seek.CreateBuilder(col.Find(filter)),
        };
    }

    [Theory, MemberData(nameof(Cases))]
    public Task Bool(string origin, bool descending) => AssertWalks(origin, descending, r => r.Flag);

    [Theory, MemberData(nameof(Cases))]
    public Task NullableBool(string origin, bool descending) => AssertWalks(origin, descending, r => r.MaybeFlag);

    [Theory, MemberData(nameof(Cases))]
    public Task EnumKey(string origin, bool descending) => AssertWalks(origin, descending, r => r.Stage);

    [Theory, MemberData(nameof(Cases))]
    public Task NullableEnum(string origin, bool descending) => AssertWalks(origin, descending, r => r.MaybeStage);

    [Theory, MemberData(nameof(Cases))]
    public Task EnumStoredAsText(string origin, bool descending) => AssertWalks(origin, descending, r => r.StageText);

    [Theory, MemberData(nameof(Cases))]
    public Task Binary(string origin, bool descending) => AssertWalks(origin, descending, r => r.Binary);

    private async Task AssertWalks<TKey>(string origin, bool descending, Expression<Func<Row, TKey>> key)
    {
        var col = await SeedAsync("key_types");
        var ordered = descending
            ? col.AsQueryable().OrderByDescending(key).ThenByDescending(r => r.Id)
            : col.AsQueryable().OrderBy(key).ThenBy(r => r.Id);
        var expected = ordered.Select(r => r.Seq).ToList();

        ValueTask<SeekResult<Row>> Page(string? token)
        {
            var builder = Builder(Seek, origin, col).WithRequest(new SeekRequest { Token = token, PageSize = 7 });
            return (descending
                ? builder.OrderByDescending(key).OrderByDescending(r => r.Id)
                : builder.OrderBy(key).OrderBy(r => r.Id)).ToSeekResultAsync();
        }

        var page = await Page(null);
        var forward = page.Items.Select(r => r.Seq).ToList();
        while (page.NextToken is { } next && forward.Count <= expected.Count)
        {
            page = await Page(next);
            forward.AddRange(page.Items.Select(r => r.Seq));
        }
        Assert.Equal(expected, forward);

        var backward = page.Items.Select(r => r.Seq).ToList();
        while (page.PreviousToken is { } previous && backward.Count <= expected.Count)
        {
            page = await Page(previous);
            backward.InsertRange(0, page.Items.Select(r => r.Seq));
        }
        Assert.Equal(expected, backward);
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task EmptyPage_LeadsBack(string origin, bool descending)
    {
        var col = await SeedAsync("empty_page");

        ValueTask<SeekResult<Row>> Page(FilterDefinition<Row>? filter, string? token)
        {
            var builder = Builder(Seek, origin, col, filter).WithRequest(new SeekRequest { Token = token, PageSize = 5 });
            return (descending
                ? builder.OrderByDescending(r => r.MaybeStage).OrderByDescending(r => r.Id)
                : builder.OrderBy(r => r.MaybeStage).OrderBy(r => r.Id)).ToSeekResultAsync();
        }

        var first = await Page(null, null);
        var ids = first.Items.Select(r => r.Id).ToArray();
        var onlyFirst = Builders<Row>.Filter.In(r => r.Id, ids);

        var empty = await Page(onlyFirst, first.NextToken);
        Assert.Empty(empty.Items);
        Assert.NotNull(empty.PreviousToken);

        var back = await Page(onlyFirst, empty.PreviousToken);
        Assert.Equal(ids, back.Items.Select(r => r.Id));
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task AppendKey_ReturnsEveryDocumentOnce(string origin, bool descending)
    {
        var col = await SeedAsync("append_key");
        var services = new ServiceCollection();
        services.AddSeekKitMongo(o => o.NonUniqueSort = SeekNonUniqueSortBehavior.AppendKey);
        var seek = services.BuildServiceProvider().GetRequiredService<ISeekMongoService>();

        var seen = new List<int>();
        string? token = null;
        do
        {
            var builder = Builder(seek, origin, col).WithRequest(new SeekRequest { Token = token, PageSize = 7 });
            var page = await (descending ? builder.OrderByDescending(r => r.Stage) : builder.OrderBy(r => r.Stage)).ToSeekResultAsync();
            seen.AddRange(page.Items.Select(r => r.Seq));
            token = page.NextToken;
        } while (token is not null && seen.Count < 100);

        Assert.Equal(40, seen.Count);
        Assert.Equal(40, seen.Distinct().Count());
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task TokenOfAnotherScope_IsRejected(string origin, bool descending)
    {
        var col = await SeedAsync("scope");
        ValueTask<SeekResult<Row>> Page(string? token, string tenant)
        {
            var builder = Builder(Seek, origin, col).WithRequest(new SeekRequest { Token = token, PageSize = 7 }).WithTokenScope(tenant);
            return (descending ? builder.OrderByDescending(r => r.Id) : builder.OrderBy(r => r.Id)).ToSeekResultAsync();
        }

        var first = await Page(null, "a");
        Assert.Equal(7, (await Page(first.NextToken, "a")).Items.Count());
        var ex = await Assert.ThrowsAsync<SeekTokenException>(async () => await Page(first.NextToken, "b"));
        Assert.Equal(SeekTokenError.ScopeMismatch, ex.Error);
    }
}
