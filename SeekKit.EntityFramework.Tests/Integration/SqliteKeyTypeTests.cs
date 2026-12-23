using SeekKit.EntityFramework.IntegrationTests.Shared;

namespace SeekKit.EntityFramework.Tests.Integration;

public sealed class SqliteKeyTypeFixture : IAsyncLifetime, IKeyTypeFixture
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public DatabaseStrategy Strategy { get; } = DatabaseStrategy.ForSqlite();

    public KeyTypeDbContext CreateKeyTypeContext()
        => new(new DbContextOptionsBuilder<KeyTypeDbContext>().UseSqlite(_connection).Options);

    public async Task InitializeAsync()
    {
        _connection.Open();
        await using var db = CreateKeyTypeContext();
        await db.CreateAndSeedAsync();
    }

    public Task DisposeAsync() => _connection.DisposeAsync().AsTask();
}

public sealed class SqliteKeyTypeTests(SqliteKeyTypeFixture fixture)
    : KeyTypeTests(fixture), IClassFixture<SqliteKeyTypeFixture>;
