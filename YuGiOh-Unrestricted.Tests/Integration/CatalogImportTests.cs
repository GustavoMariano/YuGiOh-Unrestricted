using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class CatalogImportTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private const string Basic = """{"data":[{"id":700,"name":"Test card","type":"Normal Monster"}]}""";

    [Fact]
    public async Task DirectRequestsRequireAValidSessionAdminPrivilegeAndAntiforgery()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        using var anonymous = await Post(browser, Basic, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var registration = await AuthenticationTests.SubmitAsync(browser, "/auth/register", "/login",
            ("nickname", "ForgedPrivilege"), ("password", "abc"), ("IsAdmin", "true"));
        Assert.Equal(HttpStatusCode.Redirect, registration.StatusCode);
        using var login = await AuthenticationTests.SubmitAsync(browser, "/auth/login", "/login",
            ("nickname", "ForgedPrivilege"), ("password", "abc"), ("IsAdmin", "true"));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        Assert.False((await db.Users.AsNoTracking().SingleAsync(Stop)).IsAdmin);
        using var forbidden = await Post(browser, Basic, null);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await db.Users.ExecuteUpdateAsync(set => set.SetProperty(user => user.IsAdmin, true), Stop);
        using var missingToken = await Post(browser, Basic, null);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        var token = await Token(browser);
        Assert.Equal(1, (await Import(browser, Basic, token)).Inserted);
        await db.Users.ExecuteUpdateAsync(set => set.SetProperty(user => user.IsAdmin, false), Stop);
        using var revoked = await Post(browser, Basic.Replace("Test card", "Unauthorized update"), token);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Equal("Test card", (await db.Cards.SingleAsync(Stop)).Name);
    }

    [Theory]
    [InlineData("{", "format")]
    [InlineData("null", "data")]
    [InlineData("[]", "data")]
    [InlineData("{\"cards\":[]}", "data")]
    [InlineData("{\"data\":{}}", "data")]
    [InlineData("{\"data\":[]}", "empty")]
    [InlineData("{\"data\":[{\"id\":1,\"name\":\"\\ud800\",\"type\":\"Token\"}]}", "format")]
    public async Task RejectsInvalidDocuments(string json, string code)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await GrantAdmin(host, browser);
        using var response = await Post(browser, json, await Token(browser));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Stop)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task FileUtf8BomAndPastedJsonShareValidationAndReportFirstValidDuplicates()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await GrantAdmin(host, browser);
        var token = await Token(browser);
        const string json = """
            {"data":[{"id":19,"type":"Normal Monster"},{"id":-1,"name":"Negative","type":"Spell Card"},
             {"id":19,"name":"Água 雪","type":"Flip Effect Monster","desc":"Linha 1\nLinha 2","atk":0,"def":-1,"race":"Aqua","attribute":"DIVINE",
              "card_images":[{"id":500,"image_url":"https://example.org/first.png"},{"id":19,"image_url":"https://example.org/alternate.png"}],"card_prices":[{"sample":2}]},
             {"id":19,"name":"Duplicate","type":"Spell Card"},{"id":20,"name":"Unknown","type":"Mystery Monster"},
             {"id":21,"name":"Token","type":"Token","race":"Warrior","card_images":[]},
             {"id":22,"name":"Magic","type":"Spell Card","race":"Quick-Play"},{"id":23,"name":"Trap","type":"Trap Card","race":"Counter","atk":null},
             {"name":"Missing","type":"Spell Card"},{"id":24,"name":"Wrong shape","type":"Effect Monster","atk":"0"}]}
            """;
        var file = await Import(browser, "\uFEFF" + json, token, "Cartas de teste.JSON");
        Assert.Equal((10, 4, 0, 0, 1, 5), Counts(file));
        Assert.Equal([1, 2, 5, 9, 10], file.Issues.Select(issue => issue.Position));
        Assert.Equal((10, 0, 0, 4, 1, 5), Counts(await Import(browser, json, token)));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var cards = await db.Cards.ToDictionaryAsync(card => card.CardId, Stop);
        Assert.Equal("Água 雪", cards[19].Name);
        Assert.Equal("Linha 1\nLinha 2", cards[19].Description);
        Assert.Equal("https://example.org/first.png", cards[19].ImageUrl);
        Assert.Equal((0, -1, "DIVINE"), (cards[19].Attack, cards[19].Defense, cards[19].Attribute));
        Assert.Equal(ECardType.Monster, cards[21].Type);
        Assert.Equal("Warrior", cards[21].Race);
        Assert.Null(cards[21].Attack);
        Assert.Null(cards[21].Defense);
        Assert.Null(cards[21].Level);
        Assert.Null(cards[21].Attribute);
        Assert.Equal("Quick-Play", cards[22].Race);
        Assert.Equal("Counter", cards[23].Race);
    }

    [Fact]
    public async Task MergesOnlyFieldsReceivedAndKeepsDeckReferencesAndValidImage()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await GrantAdmin(host, browser);
        var token = await Token(browser);
        const string initial = """
            {"data":[{"id":700,"name":"Test card","type":"Normal Monster","atk":-1,"def":100,"level":4,
              "race":"Dragon","attribute":"DARK","desc":"Original","card_images":[{"image_url":"https://example.org/main.png"}]}]}
            """;
        await Import(browser, initial, token);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var original = await db.Cards.AsNoTracking().SingleAsync(Stop);
        var owner = await db.Users.AsNoTracking().SingleAsync(Stop);
        db.Decks.Add(new Deck { UserId = owner.Id, Cards = [new DeckCard { CardId = original.Id, Count = 2 }] });
        await db.SaveChangesAsync(Stop);

        const string patch = """
            {"data":[{"id":700,"name":"Corrected","type":"Effect Monster","atk":0,"def":null,
             "race":"  ","attribute":"DIVINE","desc":null,"card_images":[{"image_url":"javascript:bad"}]}]}
            """;
        Assert.Equal((1, 0, 1, 0, 0, 0), Counts(await Import(browser, patch, token)));
        Assert.Equal((1, 0, 0, 1, 0, 0), Counts(await Import(browser, patch, token)));
        var entry = await db.DeckCards.AsNoTracking().Include(row => row.Card).SingleAsync(Stop);
        Assert.Equal(original.Id, entry.CardId);
        Assert.Equal(2, entry.Count);
        Assert.Equal("Dragon", entry.Card.Race);
        Assert.Equal("DIVINE", entry.Card.Attribute);
        Assert.Equal(original.Description, entry.Card.Description);
        Assert.Equal(original.ImageUrl, entry.Card.ImageUrl);
        Assert.Equal((0, null, 4), (entry.Card.Attack, entry.Card.Defense, entry.Card.Level));

        await Import(browser, """{"data":[{"id":700,"name":"Magic","type":"Spell Card","atk":200,"race":"Equip"}]}""", token);
        var magic = await db.Cards.AsNoTracking().SingleAsync(Stop);
        Assert.Equal(original.Id, magic.Id);
        Assert.Equal("Equip", magic.Race);
        Assert.Null(magic.Attribute);
        Assert.Null(magic.Attack);
        Assert.Null(magic.Defense);
        Assert.Null(magic.Level);
        Assert.Equal(original.ImageUrl, magic.ImageUrl);
    }

    [Fact]
    public async Task IntermediatePersistenceFailureRollsBackUpdatesAndInsertsAndConcurrentRetriesAreIdempotent()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await GrantAdmin(host, browser);
        var token = await Token(browser);
        await Import(browser, Basic, token);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var originalId = await db.Cards.Select(card => card.Id).SingleAsync(Stop);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER StopCatalogBatch BEFORE INSERT ON Cards
            WHEN NEW.CardId = 828 BEGIN SELECT RAISE(ABORT, 'test rollback'); END
            """, Stop);
        var data = JsonSerializer.Serialize(new { data = Enumerable.Range(700, 129)
            .Select(id => new { id, name = $"Card {id}", type = "Union Effect Monster" }) });
        using var failed = await Post(browser, data, token);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal("Test card", (await db.Cards.AsNoTracking().SingleAsync(Stop)).Name);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER StopCatalogBatch", Stop);
        var both = await Task.WhenAll(Import(browser, data, token), Import(browser, data, token));
        Assert.Contains(both, result => Counts(result) == (129, 128, 1, 0, 0, 0));
        Assert.Contains(both, result => Counts(result) == (129, 0, 0, 129, 0, 0));
        Assert.Equal(129, await db.Cards.CountAsync(Stop));
        Assert.Equal(originalId, await db.Cards.Where(card => card.CardId == 700).Select(card => card.Id).SingleAsync(Stop));
    }

    [Fact]
    public async Task AppliesByteLimitToBothSourcesAndUnknownContentLength()
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await GrantAdmin(host, browser);
        var token = await Token(browser);
        var maximum = Basic.PadRight(CardService.CatalogLimitBytes);
        Assert.Equal(1, (await Import(browser, maximum, token, "large.json")).Inserted);
        Assert.Equal(1, (await Import(browser, maximum, token)).Unchanged);
        using var file = await Post(browser, maximum + " ", token, "large.json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, file.StatusCode);
        using var request = Request(new UnmeasuredJson(maximum + " "), token, null);
        using var paste = await browser.SendAsync(request, Stop);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, paste.StatusCode);
    }

    private static (int, int, int, int, int, int) Counts(CatalogImportResult result) =>
        (result.Total, result.Inserted, result.Updated, result.Unchanged, result.Duplicates, result.Invalid);

    private static async Task GrantAdmin(ApplicationTests.TestHost host, HttpClient client)
    {
        await AuthenticationTests.SignInAsync(client, "CatalogAdmin");
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Users.ExecuteUpdateAsync(set => set.SetProperty(user => user.IsAdmin, true), Stop);
    }

    private static async Task<string> Token(HttpClient browser)
    {
        var html = await browser.GetStringAsync("/import-cards", Stop);
        return WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value);
    }

    private static async Task<CatalogImportResult> Import(HttpClient browser, string content, string token, string? file = null)
    {
        using var response = await Post(browser, content, token, file);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CatalogImportResult>(Stop))!;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient browser, string content, string? token, string? file = null)
    {
        using var request = Request(new StringContent(content, Encoding.UTF8, "application/json"), token, file);
        return await browser.SendAsync(request, Stop);
    }

    private static HttpRequestMessage Request(HttpContent content, string? token, string? file)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/import-cards") { Content = content };
        if (token is not null) request.Headers.Add("RequestVerificationToken", token);
        if (file is not null) request.Headers.Add("X-Catalog-Filename", Uri.EscapeDataString(file));
        return request;
    }

    private sealed class UnmeasuredJson : HttpContent
    {
        private readonly byte[] bytes;

        public UnmeasuredJson(string content)
        {
            bytes = Encoding.UTF8.GetBytes(content);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(bytes, Stop).AsTask();
    }
}
