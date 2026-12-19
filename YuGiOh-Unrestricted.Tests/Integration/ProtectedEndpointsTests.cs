using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class ProtectedEndpointsTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/auth/logout")]
    [InlineData("/decks/create")]
    [InlineData("/lobby/create")]
    [InlineData("/lobby/join")]
    [InlineData("/deckbuilder/00000000-0000-0000-0000-000000000000/add")]
    public async Task AnonymousPostIsRejected(string path)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var client = host.CreateHttpsClient();
        using var response = await client.PostAsync(path, new FormUrlEncodedContent([]), Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ChangingDecksRequiresPostAndAValidFormToken()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var client = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(client, "DeckAuthor");
        var page = await client.GetStringAsync("/decks/create", Stop);
        Assert.Contains("Create new deck", page);
        using var missing = await client.PostAsync("/decks/create", new FormUrlEncodedContent([]), Stop);
        using var invalid = await client.PostAsync("/decks/create", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = "invalid" }), Stop);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        Assert.Empty(await db.Decks.ToListAsync(Stop));
        using var valid = await AuthenticationTests.SubmitAsync(client, "/decks/create", "/decks/create");
        Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
        var deck = await db.Decks.Include(d => d.User).SingleAsync(Stop);
        Assert.Equal("DeckAuthor", deck.User.Nickname);
        Assert.Equal($"/deckbuilder/{deck.Id}", valid.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task LobbyPersistsIdentityFromValidatedSessionsForTwoPlayers()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var owner = host.CreateHttpsClient();
        using var guest = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(owner, "LobbyOwner");
        await AuthenticationTests.SignInAsync(guest, "LobbyGuest");
        using var created = await AuthenticationTests.SubmitAsync(owner, "/lobby/create", "/lobby", ("userId", Guid.Empty.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var code = created.Headers.Location!.OriginalString.Split('/').Last();
        using var joined = await AuthenticationTests.SubmitAsync(guest, "/lobby/join", "/lobby", ("code", code), ("nickname", "Ignored form value"));
        Assert.Equal(HttpStatusCode.Redirect, joined.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var participants = await db.MatchPlayers.OrderBy(p => p.Nickname).ToListAsync(Stop);
        var accounts = await db.Users.OrderBy(u => u.Nickname).ToListAsync(Stop);
        Assert.Equal(new[] { "LobbyGuest", "LobbyOwner" }, participants.Select(p => p.Nickname));
        Assert.Equal(accounts.Select(u => u.Id), participants.Select(p => p.UserId));
        Assert.All(participants, participant => Assert.NotEqual(Guid.Empty, participant.UserId));
    }

    [Fact]
    public async Task RetiredDuelPostCannotMutateOrRedirect()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var client = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(client, "LocalRedirectUser");
        using var response = await AuthenticationTests.SubmitAsync(client, "/battle/TEST/move", "/login",
            ("cardId", "synthetic"), ("targetUserId", Guid.NewGuid().ToString()), ("returnTo", "https://example.invalid/"));
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task AccountAttemptsAreRateLimitedByOrigin()
    {
        await using var host = new ApplicationTests.TestHost { AttemptsPerOrigin = 2 };
        await host.MigrateAsync(Stop);
        using var client = host.CreateHttpsClient();
        using var first = await AuthenticationTests.SubmitAsync(client, "/auth/login", "/login", ("nickname", "UnknownOne"));
        using var second = await AuthenticationTests.SubmitAsync(client, "/auth/login", "/login", ("nickname", "UnknownTwo"));
        using var third = await AuthenticationTests.SubmitAsync(client, "/auth/login", "/login", ("nickname", "UnknownThree"));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }
}
