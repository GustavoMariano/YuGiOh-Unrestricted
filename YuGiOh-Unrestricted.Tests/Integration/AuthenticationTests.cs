using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class AuthenticationTests
{
    private const string Password = "Synthetic test phrase only";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RegistrationIsExplicitAndHashesTheSamePasswordWithDifferentSalts()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        using var withoutToken = await browser.PostAsync("/auth/register", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["nickname"] = "NoToken", ["password"] = Password }), Stop);
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        using var absent = await SubmitAsync(browser, "/auth/login", "/login", ("nickname", "Typo"), ("password", Password));
        Assert.Equal("/login?error=1", absent.Headers.Location?.OriginalString);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        Assert.Empty(await db.Users.ToListAsync(Stop));

        using var first = await SubmitAsync(browser, "/auth/register", "/login", ("nickname", "TestAlpha"), ("password", Password));
        using var second = await SubmitAsync(browser, "/auth/register", "/login", ("nickname", "TestBeta"), ("password", Password));
        using var duplicate = await SubmitAsync(browser, "/auth/register", "/login", ("nickname", "TestAlpha"), ("password", Password));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(first.Headers.Location, duplicate.Headers.Location);
        Assert.Equal(first.Headers.Location, second.Headers.Location);

        var users = await db.Users.OrderBy(u => u.Nickname).ToListAsync(Stop);
        Assert.Equal(2, users.Count);
        Assert.NotEqual(users[0].PasswordHash, users[1].PasswordHash);
        Assert.All(users, user => Assert.DoesNotContain(Password, user.PasswordHash));
        using var incorrect = await SubmitAsync(browser, "/auth/login", "/login", ("nickname", "TestAlpha"), ("password", "Wrong synthetic test phrase"));
        Assert.Equal(absent.Headers.Location, incorrect.Headers.Location);
        using var valid = await SubmitAsync(browser, "/auth/login", "/login", ("nickname", "TestAlpha"), ("password", Password));
        Assert.Equal("/lobby", valid.Headers.Location?.OriginalString);
        using var identity = await browser.GetAsync("/auth/me", Stop);
        var payload = await identity.Content.ReadAsStringAsync(Stop);
        Assert.Equal(HttpStatusCode.OK, identity.StatusCode);
        Assert.Contains(users[0].Id.ToString(), payload);
        Assert.Contains("TestAlpha", payload);
        Assert.DoesNotContain("hash", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, payload);
        Assert.Equal("no-store", identity.Headers.CacheControl?.ToString());
        var flags = Assert.Single(valid.Headers.GetValues("Set-Cookie"), value => value.StartsWith("ygo.session=", StringComparison.Ordinal));
        Assert.Contains("httponly", flags, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", flags, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", flags, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("123")]
    [InlineData("a1b")]
    [InlineData("@!#")]
    [InlineData("🎲🃏⚔")]
    public async Task RegistrationAndLoginAcceptThreeCharactersOfAnyCategory(string value)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        using var registration = await SubmitAsync(browser, "/auth/register", "/login", ("nickname", value), ("password", value));
        Assert.Equal("/login?registered=1", registration.Headers.Location?.OriginalString);
        using var login = await SubmitAsync(browser, "/auth/login", "/login", ("nickname", value), ("password", value));
        Assert.Equal("/lobby", login.Headers.Location?.OriginalString);

        using var identity = await browser.GetAsync("/auth/me", Stop);
        Assert.Equal(HttpStatusCode.OK, identity.StatusCode);
        using var payload = JsonDocument.Parse(await identity.Content.ReadAsStringAsync(Stop));
        Assert.Equal(value, payload.RootElement.GetProperty("nickname").GetString());
    }

    [Fact]
    public async Task LoginFormShowsTheCurrentCredentialPolicy()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        var html = await browser.GetStringAsync("/login?error=input", Stop);
        Assert.Matches("name=\"password\"[^>]+minlength=\"3\"", html);
        var content = WebUtility.HtmlDecode(html);
        Assert.Contains("nickname of 3–32 characters", content);
        Assert.Contains("password of 3–128 characters", content);
    }

    [Theory]
    [InlineData("  badname", Password)]
    [InlineData("", Password)]
    [InlineData("a", Password)]
    [InlineData("ab", Password)]
    [InlineData("🎲🃏", Password)]
    [InlineData("TestName", "")]
    [InlineData("TestName", "!")]
    [InlineData("TestName", "@#")]
    [InlineData("TestName", "🎲🃏")]
    public async Task InvalidRegistrationDoesNotInsertAnAccount(string nickname, string password)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        using var response = await SubmitAsync(browser, "/auth/register", "/login", ("nickname", nickname), ("password", password));
        Assert.Equal("/login?error=input", response.Headers.Location?.OriginalString);
        using var rejectedLogin = await SubmitAsync(browser, "/auth/login", "/login", ("nickname", nickname), ("password", password));
        Assert.Equal("/login?error=1", rejectedLogin.Headers.Location?.OriginalString);
        await using var scope = host.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<GameDbContext>().Users.ToListAsync(Stop));
    }

    [Fact]
    public async Task ConcurrentRegistrationLeavesExactlyOneUser()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        var accounts = host.Services.GetRequiredService<AccountService>();
        var results = await Task.WhenAll(Task.Run(() => accounts.RegisterAsync("SharedName", Password, Stop), Stop),
            Task.Run(() => accounts.RegisterAsync("SharedName", Password, Stop), Stop));
        Assert.Single(results, registered => registered);
        await using var scope = host.Services.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<GameDbContext>().Users.ToListAsync(Stop));
    }

    [Fact]
    public async Task OldPlaintextAndMalformedHashesAreRejectedButOfficialHashCanBeUpgraded()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        var old = new User { Nickname = "xy", RequiresPasswordReset = true, PasswordHash = Password };
        var malformed = new User { Nickname = "InvalidHash", PasswordHash = "not-a-valid-hash" };
        var upgrade = new User { Nickname = "NeedsRehash" };
        upgrade.PasswordHash = new PasswordHasher<User>(Options.Create(new PasswordHasherOptions { IterationCount = 1000 }))
            .HashPassword(upgrade, Password);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.AddRange(old, malformed, upgrade);
        await db.SaveChangesAsync(Stop);

        var accounts = host.Services.GetRequiredService<AccountService>();
        Assert.Null(await accounts.LoginAsync(old.Nickname, Password, Stop));
        Assert.Null(await accounts.LoginAsync(malformed.Nickname, Password, Stop));
        Assert.NotNull(await accounts.LoginAsync(upgrade.Nickname, Password, Stop));
        var newHash = await db.Users.Where(user => user.Id == upgrade.Id).Select(user => user.PasswordHash).SingleAsync(Stop);
        Assert.NotEqual(upgrade.PasswordHash, newHash);
        Assert.Equal(PasswordVerificationResult.Success, host.Services.GetRequiredService<IPasswordHasher<User>>()
            .VerifyHashedPassword(upgrade, newHash, Password));

    }

    [Fact]
    public async Task LongPasswordKeepsItsUnicodeAndEdgeWhitespace()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        var accounts = host.Services.GetRequiredService<AccountService>();
        var phrase = " " + new string('ç', 126) + " ";
        Assert.True(await accounts.RegisterAsync("LongPasswordUser", phrase, Stop));
        Assert.NotNull(await accounts.LoginAsync("LongPasswordUser", phrase, Stop));
        Assert.Null(await accounts.LoginAsync("LongPasswordUser", phrase.Trim(), Stop));
        Assert.False(await accounts.RegisterAsync("TooLongPassword", phrase + "a", Stop));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionsWithAnOldCredentialVersionOrExpirationCannotUseProtectedEndpoints(bool changeVersion)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await SignInAsync(browser, "SessionUser");
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        if (changeVersion)
        {
            var newVersion = Guid.NewGuid();
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(user => user.CredentialVersion, newVersion), Stop);
        }
        else
        {
            await db.UserSessions.ExecuteUpdateAsync(set => set.SetProperty(session => session.ExpiresAtUtc, DateTime.UnixEpoch), Stop);
        }
        using var denied = await browser.GetAsync("/auth/me", Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task LegacyOrInvalidCookieIsRejectedAndLogoutRevokesTheOriginalTicket()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        var cookie = await SignInAsync(browser, "SignedInUser");
        using var isolated = host.CreateHttpsClient();
        isolated.DefaultRequestHeaders.Add("Cookie", "uid=" + Guid.NewGuid() + "; nick=SignedInUser");
        using var anonymous = await isolated.GetAsync("/auth/me", Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var position = cookie.IndexOf('=') + 10;
        var mutated = cookie[..position] + (cookie[position] == 'A' ? 'B' : 'A') + cookie[(position + 1)..];
        isolated.DefaultRequestHeaders.Remove("Cookie");
        isolated.DefaultRequestHeaders.Add("Cookie", mutated);
        using var tampered = await isolated.GetAsync("/auth/me", Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);

        using var logout = await SubmitAsync(browser, "/auth/logout", "/login");
        Assert.Equal("/login", logout.Headers.Location?.OriginalString);
        isolated.DefaultRequestHeaders.Remove("Cookie");
        isolated.DefaultRequestHeaders.Add("Cookie", cookie);
        using var revoked = await isolated.GetAsync("/auth/me", Stop);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    internal static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string endpoint, string page,
        params (string Field, string Value)[] fields)
    {
        var html = await client.GetStringAsync(page, Stop);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"");
        Assert.True(token.Success, "The Razor host did not render a form token.");
        using var form = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Field, field.Value))
            .Append(KeyValuePair.Create("__RequestVerificationToken", WebUtility.HtmlDecode(token.Groups[1].Value))));
        return await client.PostAsync(endpoint, form, Stop);
    }

    internal static async Task<string> SignInAsync(HttpClient client, string nickname)
    {
        using var registration = await SubmitAsync(client, "/auth/register", "/login", ("nickname", nickname), ("password", Password));
        Assert.Equal(HttpStatusCode.Redirect, registration.StatusCode);
        using var login = await SubmitAsync(client, "/auth/login", "/login", ("nickname", nickname), ("password", Password));
        Assert.Equal("/lobby", login.Headers.Location?.OriginalString);
        return Assert.Single(login.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("ygo.session=", StringComparison.Ordinal)).Split(';')[0];
    }
}
