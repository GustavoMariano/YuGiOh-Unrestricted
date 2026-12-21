using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class ResourceAuthorizationTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeletingASelectedDeckKeepsTheActiveDuelSnapshot()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var original = await duel.A.Sync();
        using var scope = duel.Host.Services.CreateScope();
        var decks = scope.ServiceProvider.GetRequiredService<IDeckService>();
        await decks.DeleteDeckAsync(duel.A.UserId, duel.A.DeckId, Stop);
        Assert.Equal(original.Self.Deck, (await duel.A.Sync()).Self.Deck);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw))).Status);
        Assert.Single((await duel.A.Sync()).Self.Hand);
    }

    [Fact]
    public async Task DeckDeletionChecksOwnershipAndCascadesOnlyComposition()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var owner = host.CreateHttpsClient();
        using var other = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(owner, "DeletingOwner");
        await AuthenticationTests.SignInAsync(other, "OtherOwner");
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var id = await db.Users.Where(user => user.Nickname == "DeletingOwner").Select(user => user.Id).SingleAsync(Stop);
        var card = new Card { Name = "Kept card" };
        var deck = new Deck { UserId = id, Name = "Delete this", Cards = [new DeckCard { Card = card }] };
        db.Decks.AddRange(deck, new Deck { UserId = id }, new Deck { UserId = id });
        await db.SaveChangesAsync(Stop);
        var url = $"/decks/{deck.Id}/delete";
        Assert.DoesNotContain("Create new deck", await owner.GetStringAsync("/decks", Stop));
        using var denied = await AuthenticationTests.SubmitAsync(other, url, "/decks");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var missingToken = await owner.PostAsync(url, new FormUrlEncodedContent([]), Stop);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        Assert.Single(await db.DeckCards.AsNoTracking().ToListAsync(Stop));
        using var deleted = await AuthenticationTests.SubmitAsync(owner, url, $"/decks?delete={deck.Id}");
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Empty(await db.DeckCards.AsNoTracking().ToListAsync(Stop));
        Assert.Equal(card.Id, await db.Cards.Select(item => item.Id).SingleAsync(Stop));
        Assert.Contains("Create new deck", await owner.GetStringAsync("/decks", Stop));
    }

    [Fact]
    public async Task DeckReadsAndAllMutationsRequireOwnershipEvenForAnotherSignedInUser()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var owner = host.CreateHttpsClient();
        using var other = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(owner, "DeckOwner");
        await AuthenticationTests.SignInAsync(other, "AnotherAccount");
        using var created = await AuthenticationTests.SubmitAsync(owner, "/decks/create", "/decks/create");
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var url = created.Headers.Location!.OriginalString;
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var card = new Card { Name = "Synthetic card" };
        db.Cards.Add(card);
        await db.SaveChangesAsync(Stop);
        using var renamed = await AuthenticationTests.SubmitAsync(owner, url + "/rename", url, ("name", "Private Deck Name"));
        using var added = await AuthenticationTests.SubmitAsync(owner, url + "/add", url, ("cardId", card.Id.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Contains("Private Deck Name", await owner.GetStringAsync(url, Stop));
        var unauthorized = await other.GetStringAsync(url, Stop);
        Assert.Contains("Deck unavailable", unauthorized);
        Assert.DoesNotContain("Private Deck Name", unauthorized);
        foreach (var action in new[] { "rename", "add", "remove" })
        {
            using var rejected = await AuthenticationTests.SubmitAsync(other, url + "/" + action, "/login",
                ("name", "Denied Name"), ("cardId", card.Id.ToString()));
            Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        }
        Assert.Equal(1, (await db.DeckCards.AsNoTracking().SingleAsync(Stop)).Count);
        using var removed = await AuthenticationTests.SubmitAsync(owner, url + "/remove", url, ("cardId", card.Id.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.Equal("Private Deck Name", (await db.Decks.AsNoTracking().SingleAsync(Stop)).Name);
        Assert.Empty(await db.DeckCards.ToListAsync(Stop));
    }

    [Fact]
    public async Task ConcurrentSeatReservationsAllowOneWinnerAndRetryDoesNotCreateADuplicate()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var players = new[] { new User { Nickname = "SeatHost" }, new User { Nickname = "FirstGuest" }, new User { Nickname = "SecondGuest" } };
        db.Users.AddRange(players);
        await db.SaveChangesAsync(Stop);
        var identities = players.Select(u => new SessionIdentity(Guid.Empty, u.Id, u.Nickname, DateTime.UtcNow.AddMinutes(10))).ToArray();
        var seats = host.Services.GetRequiredService<MatchSeats>();
        var code = await seats.CreateAsync(identities[0], Stop);
        var results = await Task.WhenAll(Task.Run(() => seats.JoinAsync(code, identities[1], Stop), Stop),
            Task.Run(() => seats.JoinAsync(code, identities[2], Stop), Stop));
        Assert.Single(results, accepted => accepted);
        var winner = identities[results[0] ? 1 : 2];
        var loser = identities[results[0] ? 2 : 1];
        Assert.True(await seats.JoinAsync(code, winner, Stop));
        Assert.True(await seats.JoinAsync(code, identities[0], Stop));
        Assert.Null(await seats.FindAsync(code, loser.UserId, Stop));
        Assert.Equal(2, await db.MatchPlayers.CountAsync(Stop));
    }

    [Fact]
    public async Task CatalogAccessUsesThePersistedPrivilegeAndIgnoresLegacyConfiguration()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(browser, "CatalogUser");
        Assert.DoesNotContain("Waiting for file", await browser.GetStringAsync("/import-cards", Stop));

        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var owner = await db.Users.AsNoTracking().SingleAsync(Stop);
        Assert.False(owner.IsAdmin);
        host.Services.GetRequiredService<IConfiguration>()["Catalog:OperatorIds:0"] = owner.Id.ToString();
        Assert.DoesNotContain("Waiting for file", await browser.GetStringAsync("/import-cards", Stop));
        Assert.DoesNotContain("href=\"/import-cards\"", await browser.GetStringAsync("/", Stop));
        await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.IsAdmin, true), Stop);
        Assert.Contains("Waiting for file", await browser.GetStringAsync("/import-cards", Stop));
        Assert.Contains("href=\"/import-cards\"", await browser.GetStringAsync("/", Stop));
        await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.IsAdmin, false), Stop);
        Assert.DoesNotContain("href=\"/import-cards\"", await browser.GetStringAsync("/", Stop));
    }

    [Fact]
    public async Task InvalidHostRollsBackBothRows()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        var seats = host.Services.GetRequiredService<MatchSeats>();
        await Assert.ThrowsAsync<MatchUnavailableException>(() => seats.CreateAsync(
            new SessionIdentity(Guid.NewGuid(), Guid.NewGuid(), "Missing synthetic user", DateTime.UtcNow.AddHours(1)), Stop));

        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        Assert.False(await db.Matches.AnyAsync(Stop));
        Assert.False(await db.MatchPlayers.AnyAsync(Stop));
    }
}
