using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Tests.Persistence;

internal sealed class SqliteTestDatabase : IDbContextFactory<GameDbContext>, IAsyncDisposable
{
    internal const string ConnectionString = "Data Source=:memory:;Foreign Keys=True;Pooling=False";
    private readonly SqliteConnection _connection = new(ConnectionString);

    public SqliteTestDatabase() => _connection.Open();

    public GameDbContext CreateContext() => new(new DbContextOptionsBuilder<GameDbContext>()
        .UseSqlite(_connection)
        .Options);

    public GameDbContext CreateDbContext() => CreateContext();

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
