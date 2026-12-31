using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Tests.Persistence;

public class MigrationTests
{
    private static readonly string[] Migrations =
    [
        "20250917030958_InitialCreate",
        "20250917045738_AddCardIdToCards",
        "20250919044930_AddMatches",
        "20250919045529_AddMatchPlayers",
        "20261218032953_SecureAccountSessions",
        "20261218062843_EnforceDataIntegrity",
        "20261218171644_TrackDuelLifecycle",
        "20261221024323_AdminCatalogMetadata",
        "20261229084600_CatalogEffectsAndTranslations",
        "20261229085941_AddExtraDeck"
    ];

    [Fact]
    public async Task LifecycleMigrationPreservesTheLegacyRoomWithoutInventingItsState()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var stop = TestContext.Current.CancellationToken;
        var user = Guid.NewGuid();
        var room = Guid.NewGuid();
        var participant = Guid.NewGuid();
        await db.GetService<IMigrator>().MigrateAsync(Migrations[5], stop);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users (Id, Nickname, PasswordHash, CredentialVersion, RequiresPasswordReset)
            VALUES ({user}, 'Legacy synthetic player', '', {Guid.NewGuid()}, 0);
            INSERT INTO Matches (Id, Code, Turn) VALUES ({room}, 'AC6100', 1);
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Seat, Nickname) VALUES ({participant}, {room}, {user}, 2, 'Legacy synthetic player');
            """, stop);
        await db.Database.MigrateAsync(stop);

        var migrated = await db.Matches.AsNoTracking().Include(match => match.Players).SingleAsync(stop);
        Assert.Equal(room, migrated.Id);
        Assert.Equal(MatchRuntimeStatus.Unknown, migrated.RuntimeStatus);
        var seat = Assert.Single(migrated.Players);
        Assert.Equal(participant, seat.Id);
        Assert.Equal(user, seat.UserId);
        Assert.Equal(2, seat.Seat);
        await db.GetService<IMigrator>().MigrateAsync(Migrations[5], stop);
        await db.Database.MigrateAsync(stop);
        Assert.Equal(MatchRuntimeStatus.Unknown, (await db.Matches.AsNoTracking().SingleAsync(stop)).RuntimeStatus);
    }

    [Fact]
    public async Task AdminCatalogMigrationKeepsExistingCredentialsSessionsAndCatalogLinks()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var stop = TestContext.Current.CancellationToken;
        await db.GetService<IMigrator>().MigrateAsync(Migrations[6], stop);
        var user = Guid.NewGuid();
        var version = Guid.NewGuid();
        var session = Guid.NewGuid();
        var card = Guid.NewGuid();
        var deck = Guid.NewGuid();
        var copy = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users (Id, Nickname, PasswordHash, CredentialVersion, RequiresPasswordReset)
            VALUES ({user}, 'Existing owner', 'existing synthetic hash', {version}, 0);
            INSERT INTO UserSessions (Id, UserId, ExpiresAtUtc, CredentialVersion)
            VALUES ({session}, {user}, '2030-01-01 00:00:00', {version});
            INSERT INTO Cards (Id, CardId, Name, Type, Attack, Defense, Description, ImageUrl)
            VALUES ({card}, 99, 'Existing card', 0, -1, 0, '', '');
            INSERT INTO Decks (Id, UserId, Name) VALUES ({deck}, {user}, 'Existing deck');
            INSERT INTO DeckCards (Id, DeckId, CardId, Count, Position) VALUES ({copy}, {deck}, {card}, 2, 0);
            """, stop);
        await db.Database.MigrateAsync(stop);
        var saved = await db.Users.AsNoTracking().SingleAsync(stop);
        Assert.Equal(user, saved.Id);
        Assert.False(saved.IsAdmin);
        Assert.False(saved.RequiresPasswordReset);
        Assert.Equal(version, saved.CredentialVersion);
        Assert.Equal("existing synthetic hash", saved.PasswordHash);
        Assert.Equal(session, (await db.UserSessions.SingleAsync(stop)).Id);
        var entry = await db.DeckCards.Include(item => item.Card).SingleAsync(stop);
        Assert.Equal(copy, entry.Id);
        Assert.Equal(deck, entry.DeckId);
        Assert.False(entry.IsExtra);
        Assert.Equal(2, entry.Count);
        Assert.Equal(0, entry.Position);
        Assert.Empty(await db.DeckCards.Where(card => card.IsExtra).ToListAsync(stop));
        Assert.Equal(card, entry.Card.Id);
        Assert.Equal(99, entry.Card.CardId);
        Assert.Equal(-1, entry.Card.Attack);
        Assert.Equal(0, entry.Card.Defense);
        Assert.Null(entry.Card.Race);
        Assert.Null(entry.Card.Attribute);
    }

    [Fact]
    public async Task EmptyDatabase_AppliesOriginalMigrationsAndPersistsRelationships()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.False(db.Database.HasPendingModelChanges());
        await db.Database.MigrateAsync(cancellationToken);
        Assert.Equal(Migrations, await db.Database.GetAppliedMigrationsAsync(cancellationToken));

        var user = new User { Nickname = "Synthetic" };
        var card = new Card { CardId = 42, Name = "Test card" };
        var deck = new Deck { User = user, Name = "Test deck", Cards = [new DeckCard { Card = card, Count = 2 }] };
        var match = new Match { Code = "AFE001", Players = [new MatchPlayer { User = user, Nickname = user.Nickname, Seat = 1 }] };
        db.AddRange(deck, match);
        await db.SaveChangesAsync(cancellationToken);

        await using var verification = database.CreateContext();
        var savedDeck = await verification.Decks.Include(d => d.User).Include(d => d.Cards)
            .ThenInclude(c => c.Card).SingleAsync(cancellationToken);
        var savedMatch = await verification.Matches.Include(m => m.Players).SingleAsync(cancellationToken);
        Assert.Equal(user.Id, savedDeck.User.Id);
        var savedCopy = Assert.Single(savedDeck.Cards);
        Assert.Equal(card.Id, savedCopy.Card.Id);
        Assert.Equal(2, savedCopy.Count);
        var savedParticipant = Assert.Single(savedMatch.Players);
        Assert.Equal(match.Id, savedParticipant.MatchId);
        Assert.Equal(user.Id, savedParticipant.UserId);
        Assert.Equal(1, savedParticipant.Seat);
    }

    [Fact]
    public async Task PreviousSchema_PreservesRowsAndUpdatesMigrationHistory()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        await db.GetService<IMigrator>().MigrateAsync(Migrations[2], cancellationToken);
        var user = new User { Nickname = "Existing synthetic user" };
        var card = new Card { CardId = 43, Name = "Existing card" };
        var deck = new Deck { User = user, Cards = [new DeckCard { Card = card, Count = 3 }] };
        var match = new Match { Code = "01D001" };
        var participantId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO Users (Id, Nickname, PasswordHash) VALUES ({user.Id}, {user.Nickname}, {"legacy synthetic password"})", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO Cards (Id, CardId, Name, Type, Description, ImageUrl) VALUES ({card.Id}, {card.CardId}, {card.Name}, {0}, {""}, {""})", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO Decks (Id, UserId, Name) VALUES ({deck.Id}, {user.Id}, {deck.Name})", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO DeckCards (Id, DeckId, CardId, Count, Position) VALUES ({Guid.NewGuid()}, {deck.Id}, {card.Id}, {3}, {0})", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO Matches (Id, Code, Turn) VALUES ({match.Id}, {match.Code}, {1})", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO MacthcPlayers (Id, MatchId, UserId, Nickname) VALUES ({participantId}, {match.Id}, {user.Id}, {user.Nickname})",
            cancellationToken);

        await db.Database.MigrateAsync(cancellationToken);

        Assert.Equal(Migrations, await db.Database.GetAppliedMigrationsAsync(cancellationToken));
        await using var verification = database.CreateContext();
        var participant = await verification.MatchPlayers.SingleAsync(cancellationToken);
        Assert.Equal(participantId, participant.Id);
        Assert.Equal(match.Id, participant.MatchId);
        Assert.Equal(user.Id, participant.UserId);
        Assert.Equal(user.Nickname, participant.Nickname);
        Assert.Equal(1, participant.Seat);
        var entry = await verification.DeckCards.Include(c => c.Card).SingleAsync(cancellationToken);
        Assert.Equal(card.Id, entry.Card.Id);
        Assert.Equal(3, entry.Count);
        var migratedUser = await verification.Users.SingleAsync(cancellationToken);
        Assert.Equal(user.Id, migratedUser.Id);
        Assert.Equal(user.Nickname, migratedUser.Nickname);
        Assert.True(migratedUser.RequiresPasswordReset);
        Assert.Empty(migratedUser.PasswordHash);
    }

    [Fact]
    public async Task Sqlite_RejectsDuplicateNicknamesAndOrphanParticipants()
    {
        await using var database = new SqliteTestDatabase();
        var cancellationToken = TestContext.Current.CancellationToken;
        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync(cancellationToken);
            db.Users.Add(new User { Nickname = "Unique synthetic user" });
            await db.SaveChangesAsync(cancellationToken);
            db.Users.Add(new User { Nickname = "Unique synthetic user" });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(cancellationToken));
        }

        await using var verification = database.CreateContext();
        var existingUser = await verification.Users.SingleAsync(cancellationToken);
        verification.MatchPlayers.Add(new MatchPlayer { MatchId = Guid.NewGuid(), UserId = existingUser.Id, Nickname = "Orphan", Seat = 1 });
        await Assert.ThrowsAsync<DbUpdateException>(() => verification.SaveChangesAsync(cancellationToken));
    }

    [Fact]
    public async Task Sqlite_CascadesOwnedRowsAndRestrictsSharedReferences()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        await db.Database.MigrateAsync(cancellationToken);
        var user = new User { Nickname = "Synthetic cascade" };
        var firstCard = new Card { Name = "First" };
        var secondCard = new Card { Name = "Second" };
        var deck = new Deck { User = user, Cards = [new DeckCard { Card = firstCard }, new DeckCard { Card = secondCard }] };
        var match = new Match { Code = "DE1E7E", Players = [new MatchPlayer { User = user, Seat = 1 }] };
        db.UserSessions.Add(new UserSession { User = user, CredentialVersion = user.CredentialVersion, ExpiresAtUtc = DateTime.UtcNow });
        db.AddRange(deck, match);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            db.Cards.Where(c => c.Id == firstCard.Id).ExecuteDeleteAsync(cancellationToken));
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync(cancellationToken));
        Assert.Equal(2, await db.DeckCards.CountAsync(cancellationToken));
        Assert.Single(await db.UserSessions.ToListAsync(cancellationToken));
        await db.Matches.Where(m => m.Id == match.Id).ExecuteDeleteAsync(cancellationToken);
        await db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync(cancellationToken);
        await db.Cards.Where(c => c.Id == firstCard.Id).ExecuteDeleteAsync(cancellationToken);

        Assert.Empty(await db.Decks.ToListAsync(cancellationToken));
        Assert.Empty(await db.DeckCards.ToListAsync(cancellationToken));
        Assert.Empty(await db.MatchPlayers.ToListAsync(cancellationToken));
        Assert.Empty(await db.UserSessions.ToListAsync(cancellationToken));
        Assert.Equal(secondCard.Id, (await db.Cards.SingleAsync(cancellationToken)).Id);
    }
}
