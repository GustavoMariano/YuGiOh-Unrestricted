using System.Net;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class ApplicationTests : IClassFixture<ApplicationTests.TestHost>, IAsyncLifetime
{
    private readonly TestHost _host;

    public ApplicationTests(TestHost host) => _host = host;

    public async ValueTask InitializeAsync() => await _host.MigrateAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("/", "Welcome to")]
    [InlineData("/login", "name=\"password\"")]
    [InlineData("/lobby", "You need to login")]
    [InlineData("/decks", "You need to login")]
    [InlineData("/import-cards", "You need to login")]
    public async Task PublicPages_RenderExistingRazorContent(string route, string expectedContent)
    {
        using var client = _host.CreateHttpsClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(expectedContent, html);
        Assert.Contains("_framework/blazor.server.js", html);
    }

    [Fact]
    public async Task BlazorBootstrap_IsServedAtThePathUsedByTheHostPage()
    {
        using var client = _host.CreateHttpsClient();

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
        Assert.Equal(_host.ConnectionString, context.Database.GetConnectionString());
        var cancellationToken = TestContext.Current.CancellationToken;
        await context.Database.OpenConnectionAsync(cancellationToken);
        Assert.Empty(await services.GetRequiredService<ICardService>().SearchAsync(null, null));
    }

    [Theory]
    [InlineData("/_blazor/negotiate?negotiateVersion=1", true)]
    [InlineData("/gamehub/negotiate?negotiateVersion=1", false)]
    public async Task SignalR_BlazorOffersTransportAndGameHubRequiresAuthentication(string endpoint, bool publicEndpoint)
    {
        using var client = _host.CreateHttpsClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var response = await client.PostAsync(endpoint, null, cancellationToken);

        Assert.Equal(publicEndpoint ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode);
        if (!publicEndpoint) return;
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Contains(payload.RootElement.GetProperty("availableTransports").EnumerateArray(),
            transport => transport.GetProperty("transport").GetString() == "WebSockets");
    }

    public sealed class TestHost : WebApplicationFactory<Program>
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"ygo-tests-{Guid.NewGuid():N}.sqlite");
        public int AttemptsPerOrigin { get; init; } = 10;
        public string? DatabasePath { get; init; }
        public TimeProvider? Clock { get; init; }
        public Action<IServiceCollection>? AdditionalServices { get; init; }
        public string ConnectionString => new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath ?? _path, ForeignKeys = true, Pooling = false
        }.ToString();

        public HttpClient CreateHttpsClient() => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });

        public async Task MigrateAsync(CancellationToken cancellationToken)
        {
            await using var db = new GameDbContext(new DbContextOptionsBuilder<GameDbContext>()
                .UseSqlite(ConnectionString).Options);
            await db.Database.MigrateAsync(cancellationToken);
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            File.Delete(_path);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseStaticWebAssets();
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = ConnectionString,
                    ["Authentication:AttemptsPerOrigin"] = AttemptsPerOrigin.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["DuelRuntime:SweepSeconds"] = Clock is null ? "5" : "3600",
                    ["DuelRuntime:RetentionSeconds"] = Clock is null ? "1800" : "20",
                    ["DuelRuntime:ReconnectingSeconds"] = Clock is null ? "20" : "4"
                }));
            builder.ConfigureTestServices(services =>
            {
                if (Clock is { } clock)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(clock);
                }
                AdditionalServices?.Invoke(services);
            });
        }
    }
}
