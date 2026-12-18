using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class ApplicationTests : IClassFixture<ApplicationTests.TestHost>
{
    private readonly TestHost _host;

    public ApplicationTests(TestHost host) => _host = host;

    [Theory]
    [InlineData("/", "Welcome to")]
    [InlineData("/login", "name=\"password\"")]
    [InlineData("/lobby", "You need to login")]
    [InlineData("/decks", "Your Decks")]
    [InlineData("/import-cards", "Import Cards")]
    public async Task PublicPages_RenderExistingRazorContent(string route, string expectedContent)
    {
        using var client = _host.CreateClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(expectedContent, html);
        Assert.Contains("_framework/blazor.server.js", html);
    }

    [Fact]
    public async Task BlazorBootstrap_IsServedAtThePathUsedByTheHostPage()
    {
        using var client = _host.CreateClient();

        using var response = await client.GetAsync("/_framework/blazor.server.js", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("javascript", response.Content.Headers.ContentType?.MediaType ?? "");
    }

    [Fact]
    public async Task Host_ResolvesServicesAndUsesOnlyTheTestDatabase()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Assert.NotNull(services.GetRequiredService<IDeckService>());
        Assert.NotNull(services.GetRequiredService<ICardService>());
        Assert.NotNull(services.GetRequiredService<IMatchRuntime>());
        var context = services.GetRequiredService<GameDbContext>();
        Assert.True(context.Database.IsSqlite());
        Assert.Equal(SqliteTestDatabase.ConnectionString, context.Database.GetConnectionString());
        var cancellationToken = TestContext.Current.CancellationToken;
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);
        Assert.Empty(await services.GetRequiredService<ICardService>().SearchAsync(null, null));
    }

    [Theory]
    [InlineData("/_blazor/negotiate?negotiateVersion=1")]
    [InlineData("/gamehub/negotiate?negotiateVersion=1")]
    public async Task SignalR_OffersWebSocketTransport(string endpoint)
    {
        using var client = _host.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var response = await client.PostAsync(endpoint, null, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Contains(payload.RootElement.GetProperty("availableTransports").EnumerateArray(),
            transport => transport.GetProperty("transport").GetString() == "WebSockets");
    }

    public sealed class TestHost : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseStaticWebAssets();
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Default"] = SqliteTestDatabase.ConnectionString }));
        }
    }
}
