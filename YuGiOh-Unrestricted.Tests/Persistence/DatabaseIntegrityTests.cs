using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

namespace YuGiOh_Unrestricted.Tests.Persistence;

public class DatabaseIntegrityTests
{
    private const string PreviousMigration = "20261218032953_SecureAccountSessions";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigratedSchemaMatchesTheCurrentModelAndPassesSqliteChecks()
    {
        await using var migrated = new SqliteTestDatabase();
        await using var modelOnly = new SqliteTestDatabase();
        await using var db = migrated.CreateContext();
        await using var model = modelOnly.CreateContext();
        await db.Database.MigrateAsync(Stop);
        await model.Database.ExecuteSqlRawAsync(model.Database.GenerateCreateScript(), Stop);

        const string domainSchema = """
            SELECT name, sql FROM sqlite_schema WHERE sql IS NOT NULL AND name NOT GLOB '__EF*' ORDER BY name
            """;
        var expected = await ReadAsync(model, domainSchema);
        Assert.Equal(expected.Select(NormalizeSql), (await ReadAsync(db, domainSchema)).Select(NormalizeSql));
        // ALTER TABLE appends columns while EF's create script places them in model order.
        foreach (var table in new[] { "Cards", "Users", "DeckCards" })
        {
            var columns = $"SELECT name, type, [notnull], dflt_value, pk FROM pragma_table_info('{table}') ORDER BY name";
            Assert.Equal(await ReadAsync(model, columns), await ReadAsync(db, columns));
        }
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Stop));
        await CheckPragmas(db);
    }

    [Fact]
    public async Task UpgradeAndDowngradePreserveValidRowsAndRestoreOnlyTheOldDefaults()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await SeedPreviousAsync(db);
        var before = await RowsWithoutSeat(db);
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT dflt_value FROM pragma_table_info('Cards') WHERE name = 'CardId'")));

        await db.Database.MigrateAsync(Stop);
        Assert.Equal(before, await RowsWithoutSeat(db));
        Assert.Equal(["First|1", "Second|2"], await ReadAsync(db, "SELECT Nickname, Seat FROM MatchPlayers ORDER BY Seat"));
        Assert.Equal(["HasEffect|0"], await ReadAsync(db, "SELECT name, dflt_value FROM pragma_table_info('Cards') WHERE dflt_value IS NOT NULL"));
        Assert.Equal(["IsAdmin|0"], await ReadAsync(db, "SELECT name, dflt_value FROM pragma_table_info('Users') WHERE dflt_value IS NOT NULL"));
        await CheckPragmas(db);

        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration, Stop);
        Assert.Equal(before, await RowsWithoutSeat(db));
        Assert.Equal("0", Assert.Single(await ReadAsync(db, "SELECT dflt_value FROM pragma_table_info('Cards') WHERE name = 'CardId'")));
        await CheckPragmas(db);
        await db.Database.MigrateAsync(Stop);
        Assert.Equal(before, await RowsWithoutSeat(db));
        Assert.Equal(["First|1", "Second|2"], await ReadAsync(db, "SELECT Nickname, Seat FROM MatchPlayers ORDER BY Seat"));
    }

    [Theory]
    [InlineData("INSERT INTO Matches SELECT 'duplicate', Code, Turn FROM Matches", "Matches.Code")]
    [InlineData("UPDATE Matches SET Code = 'invalid'", "CK_Matches_Code")]
    [InlineData("DELETE FROM MatchPlayers WHERE Nickname = 'Second'; INSERT INTO MatchPlayers SELECT 'duplicate', MatchId, Nickname, UserId FROM MatchPlayers", "MatchPlayers.MatchId, MatchPlayers.UserId")]
    [InlineData("INSERT INTO MatchPlayers SELECT 'third', MatchId, Nickname, (SELECT Id FROM Users WHERE Nickname = 'Third') FROM MatchPlayers LIMIT 1", "CK_MatchPlayers_Seat")]
    [InlineData("UPDATE MatchPlayers SET UserId = '00000000-0000-0000-0000-000000000000' WHERE Nickname = 'Second'", "FOREIGN KEY")]
    [InlineData("PRAGMA foreign_keys = OFF; UPDATE DeckCards SET DeckId = 'orphan'; PRAGMA foreign_keys = ON;", "T04_Invalid_Foreign_Keys")]
    [InlineData("INSERT INTO Cards SELECT 'duplicate', Name, Type, Attack, Defense, Level, Description, ImageUrl, CardId FROM Cards WHERE CardId = 42", "Cards.CardId")]
    [InlineData("INSERT INTO DeckCards SELECT 'duplicate', DeckId, CardId, Count, Position FROM DeckCards", "DeckCards.DeckId, DeckCards.CardId")]
    [InlineData("UPDATE DeckCards SET Count = -1", "CK_DeckCards_Count")]
    [InlineData("UPDATE Cards SET CardId = -1 WHERE CardId = 42", "CK_Cards_CardId")]
    [InlineData("UPDATE UserSessions SET ExpiresAtUtc = 'invalid'", "CK_UserSessions_Dates")]
    [InlineData("ALTER TABLE Matches RENAME COLUMN Code TO OriginalCode; ALTER TABLE Matches ADD COLUMN Code TEXT;", "Matches.Code")]
    public async Task IncompatibleLegacyDataCausesRollbackWithoutDiscardingRows(string legacySql, string diagnostic)
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await SeedPreviousAsync(db);
        await db.Database.ExecuteSqlRawAsync(legacySql, Stop);
        var before = await RowsWithoutSeat(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync(Stop));
        Assert.Contains(diagnostic, error.Message);
        Assert.Equal(before, await RowsWithoutSeat(db));
        Assert.Equal(PreviousMigration, (await db.Database.GetAppliedMigrationsAsync(Stop)).Last());
        Assert.Empty(await ReadAsync(db, "SELECT name FROM pragma_table_info('MatchPlayers') WHERE name = 'Seat'"));
        Assert.Empty(await ReadAsync(db, "SELECT name FROM sqlite_temp_schema WHERE name LIKE 'T04_%'"));
    }

    [Fact]
    public async Task RawLobbyWritesRequireUniqueCodeDistinctUsersAndOneOfTwoSeats()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await SeedPreviousAsync(db);
        await db.Database.MigrateAsync(Stop);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Matches (Id, Code, Turn) VALUES ('other-room', 'ABC002', 1);
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Seat, Nickname)
            SELECT 'host', 'other-room', Id, 1, Nickname FROM Users WHERE Nickname = 'First';
            """, Stop);

        await Reject(db, "INSERT INTO Matches (Id, Code, Turn) VALUES ('new-room', 'ABC002', 1)", 2067);
        await Reject(db, "INSERT INTO Matches (Id, Code, Turn) VALUES ('new-room', 'abc002', 1)", 275);
        await Reject(db, "INSERT INTO MatchPlayers SELECT 'dupe', MatchId, UserId, 2, Nickname FROM MatchPlayers WHERE Id = 'host'", 2067);
        await Reject(db, "INSERT INTO MatchPlayers SELECT 'occupied', 'other-room', Id, 1, Nickname FROM Users WHERE Nickname = 'Second'", 2067);
        await Reject(db, "INSERT INTO MatchPlayers VALUES ('missing-user', 'other-room', 'missing', 2, 'Nobody')", 787);
        await Reject(db, "INSERT INTO MatchPlayers SELECT 'missing-room', 'missing', Id, 2, Nickname FROM Users WHERE Nickname = 'Second'", 787);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO MatchPlayers SELECT 'guest', 'other-room', Id, 2, Nickname FROM Users WHERE Nickname = 'Second'", Stop);
        await Reject(db, "INSERT INTO MatchPlayers SELECT 'third', 'other-room', Id, 3, Nickname FROM Users WHERE Nickname = 'Third'", 275);
        await Reject(db, "UPDATE MatchPlayers SET Seat = NULL WHERE Id = 'guest'", 1299);
        Assert.Equal(["First", "Second"], await ReadAsync(db, "SELECT Nickname FROM MatchPlayers WHERE MatchId='other-room' ORDER BY Seat"));
        await CheckPragmas(db);
    }

    [Fact]
    public async Task RawDeckCatalogAndSessionWritesEnforceTechnicalLimits()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await SeedPreviousAsync(db);
        await db.Database.MigrateAsync(Stop);

        await Reject(db, "UPDATE DeckCards SET Count = 0", 275);
        await Reject(db, "UPDATE DeckCards SET Count = 1.5", 275);
        await Reject(db, "INSERT INTO DeckCards (Id, DeckId, CardId, Count, Position, IsExtra) SELECT 'dupe', DeckId, CardId, 1, 0, IsExtra FROM DeckCards", 2067);
        await Reject(db, "UPDATE DeckCards SET CardId = 'missing'", 787);
        await Reject(db, "UPDATE Decks SET UserId = 'missing'", 787);
        await Reject(db, "INSERT INTO Cards (Id, Name, Type, Description, ImageUrl) VALUES ('missing-external', 'Synthetic', 0, '', '')", 1299);
        await Reject(db, "INSERT INTO Cards (Id, CardId, Name, Type, Description, ImageUrl) VALUES ('duplicate', 42, 'Synthetic', 0, '', '')", 2067);
        await Reject(db, "UPDATE Users SET Id = 'bad' WHERE Nickname = 'Third'", 275);
        await Reject(db, "UPDATE Users SET CredentialVersion = '00000000-0000-0000-0000-000000000000' WHERE Nickname = 'Third'", 275);
        await Reject(db, "UPDATE Users SET Nickname = 'First' WHERE Nickname = 'Second'", 2067);
        await Reject(db, "UPDATE UserSessions SET UserId = 'missing'", 787);
        await Reject(db, "UPDATE UserSessions SET RevokedAtUtc = '1234'", 275);
        await Reject(db, "INSERT INTO UserSessions SELECT * FROM UserSessions", 1555);
        await db.Database.ExecuteSqlRawAsync("UPDATE DeckCards SET Count = 99; UPDATE Users SET Nickname = 'first' WHERE Nickname = 'Second';", Stop);
        Assert.Equal("99", Assert.Single(await ReadAsync(db, "SELECT Count FROM DeckCards")));
        Assert.Equal(["2"], await ReadAsync(db, "SELECT count(*) FROM Cards WHERE CardId = 0"));
        await CheckPragmas(db);
    }

    [Fact]
    public async Task CatalogBatchSkipsExternalDuplicatesButRollsBackOnOtherIntegrityErrors()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(Stop);
        var service = new CardService(database);
        var first = new Card { CardId = 7, Name = "First" };
        var dupe = new Card { CardId = 7, Name = "Duplicate" };
        Assert.Equal(1, await service.ImportAsync([first, dupe]));
        Assert.Equal(0, await service.ImportAsync([dupe]));
        Assert.Equal(first.Id, (await db.Cards.SingleAsync(Stop)).Id);

        var valid = new Card { CardId = 8, Name = "Valid" };
        var invalid = new Card { CardId = 9, Name = "Invalid enum", Type = (ECardType)99 };
        var failure = await Assert.ThrowsAsync<SqliteException>(() => service.ImportAsync([valid, invalid]));
        Assert.Equal(275, failure.SqliteExtendedErrorCode);
        Assert.False(await db.Cards.AnyAsync(c => c.Id == valid.Id, Stop));
        Assert.Equal(1, await service.ImportAsync([valid]));
    }

    private static async Task SeedPreviousAsync(GameDbContext db)
    {
        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration, Stop);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Users (Id, Nickname, PasswordHash, CredentialVersion, RequiresPasswordReset) VALUES
              ('00000000-0000-0000-0000-000000000001', 'First', '', '10000000-0000-0000-0000-000000000001', 0),
              ('00000000-0000-0000-0000-000000000002', 'Second', '', '10000000-0000-0000-0000-000000000002', 0),
              ('00000000-0000-0000-0000-000000000003', 'Third', '', '10000000-0000-0000-0000-000000000003', 0);
            INSERT INTO Cards (Id, CardId, Name, Type, Description, ImageUrl) VALUES
              ('known', 42, 'Synthetic card', 0, '', ''), ('old-a', 0, 'Old A', 0, '', ''), ('old-b', 0, 'Old B', 1, '', '');
            INSERT INTO Decks SELECT 'deck', Id, 'Existing deck' FROM Users WHERE Nickname = 'First';
            INSERT INTO DeckCards VALUES ('entry', 'deck', 'known', 2, 0);
            INSERT INTO Matches VALUES ('room', 'ABC001', 1);
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Nickname)
            SELECT 'participant-' || Nickname, 'room', Id, Nickname FROM Users WHERE Nickname <> 'Third' ORDER BY Nickname;
            INSERT INTO UserSessions
            SELECT '20000000-0000-0000-0000-000000000001', Id, CredentialVersion, '2030-01-01 01:02:03', NULL
            FROM Users WHERE Nickname = 'First';
            """, Stop);
    }

    private static async Task CheckPragmas(GameDbContext db)
    {
        Assert.Equal(["1"], await ReadAsync(db, "PRAGMA foreign_keys"));
        Assert.Equal(["ok"], await ReadAsync(db, "PRAGMA integrity_check"));
        Assert.Empty(await ReadAsync(db, "PRAGMA foreign_key_check"));
    }

    private static async Task Reject(GameDbContext db, string sql, int extendedCode)
    {
        var failure = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql, Stop));
        Assert.Equal(extendedCode, failure.SqliteExtendedErrorCode);
    }

    private static async Task<List<string>> RowsWithoutSeat(GameDbContext db)
    {
        var rows = new List<string>();
        foreach (var table in new[] { "Cards", "Decks", "DeckCards", "Matches", "MatchPlayers", "Users", "UserSessions" })
        {
            var columns = await ReadAsync(db, $"""
                SELECT name FROM pragma_table_info('{table}')
                WHERE name NOT IN ('Seat', 'RuntimeStatus', 'Race', 'Attribute', 'IsAdmin', 'NamePt', 'DescriptionPt', 'HasEffect', 'IsExtra') ORDER BY name
                """);
            rows.Add(table);
            rows.AddRange(await ReadAsync(db, $"SELECT {string.Join(", ", columns.Select(column => $"\"{column}\""))} FROM {table} ORDER BY Id"));
        }
        return rows;
    }

    private static async Task<List<string>> ReadAsync(GameDbContext db, string sql)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(Stop);
        var result = new List<string>();
        while (await reader.ReadAsync(Stop))
            result.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "<null>" : reader.GetValue(i))));
        return result;
    }

    private static string NormalizeSql(string sql)
    {
        var normalized = Regex.Replace(sql, @"\s+", " ");
        if (normalized.StartsWith("Cards|", StringComparison.Ordinal))
            return Regex.Replace(normalized, ", ?(?:(?:\"(?:Race|Attribute|NamePt|DescriptionPt)\" TEXT NULL)|(?:\"HasEffect\" INTEGER NOT NULL DEFAULT 0))", "");
        if (normalized.StartsWith("Users|", StringComparison.Ordinal))
            return Regex.Replace(normalized, ", ?\"IsAdmin\" INTEGER NOT NULL DEFAULT 0", "");
        if (normalized.StartsWith("DeckCards|", StringComparison.Ordinal))
            return Regex.Replace(normalized, ", ?\"IsExtra\" INTEGER NOT NULL DEFAULT 0", "");
        return normalized;
    }
}
