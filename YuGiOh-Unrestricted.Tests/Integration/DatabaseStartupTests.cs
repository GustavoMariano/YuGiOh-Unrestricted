using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DatabaseStartupTests
{
    [Fact]
    public async Task StartingWithoutADatabaseReportsItsPathWithoutCreatingIt()
    {
        await using var host = new ApplicationTests.TestHost();
        var path = new SqliteConnectionStringBuilder(host.ConnectionString).DataSource;

        var error = Assert.Throws<InvalidOperationException>(() => host.CreateHttpsClient());
        Assert.Contains(path, error.Message);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false, "20261218032953_SecureAccountSessions")]
    [InlineData(true, "Matches.RuntimeStatus")]
    public async Task StartingRejectsBothPendingMigrationsAndSchemaDrift(bool currentHistory, string diagnostic)
    {
        var stop = TestContext.Current.CancellationToken;
        await using var host = new ApplicationTests.TestHost();
        await using var db = new GameDbContext(new DbContextOptionsBuilder<GameDbContext>()
            .UseSqlite(host.ConnectionString).Options);
        if (currentHistory)
        {
            await db.Database.MigrateAsync(stop);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Matches DROP COLUMN RuntimeStatus", stop);
        }
        else
        {
            await db.GetService<IMigrator>().MigrateAsync("20250919045529_AddMatchPlayers", stop);
        }

        var error = Assert.Throws<InvalidOperationException>(() => host.CreateHttpsClient());
        Assert.Contains(diagnostic, error.Message);
        Assert.Equal(currentHistory ? db.Database.GetMigrations().Count() : 4, (await db.Database.GetAppliedMigrationsAsync(stop)).Count());
    }
}
