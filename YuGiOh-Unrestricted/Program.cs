using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Hubs;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Security;
using YuGiOh_Unrestricted.Infrastructure.Security;

var recovering = args.Length > 0 && args[0] == "recover-account";
var builder = WebApplication.CreateBuilder(recovering ? [] : args);
if (recovering)
{
    var recoveryConnection = RecoveryCommand.ConnectionString(args);
    if (recoveryConnection is null)
    {
        Console.Error.WriteLine("Usage: recover-account <user-id> <absolute-path-to-existing-sqlite> (interactive terminal required)");
        Environment.ExitCode = 1;
        return;
    }
    builder.Configuration["ConnectionStrings:Default"] = recoveryConnection;
}

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();
builder.Services.AddScoped<DuelCircuitPresence>();
builder.Services.AddScoped<CircuitHandler>(services => services.GetRequiredService<DuelCircuitPresence>());
builder.Services.AddControllers();
builder.Services.AddHttpClient();
builder.AddGameAuthentication();

builder.Services.AddDbContextFactory<GameDbContext>((services, opt) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var gameDatabase = new SqliteConnectionStringBuilder(configuration.GetConnectionString("Default") ?? "Data Source=game.db")
    {
        ForeignKeys = true
    };
    opt.UseSqlite(gameDatabase.ConnectionString);
});

builder.Services.AddScoped<ICardService, CardService>();
builder.Services.AddScoped<IDeckService, DeckService>();

builder.Services.AddSingleton<MatchSeats>();
builder.Services.AddOptions<DuelRuntimeOptions>().BindConfiguration("DuelRuntime")
    .Validate(options => options.RetentionSeconds > 0 && options.ReconnectingSeconds > 0 &&
        options.SweepSeconds > 0 && options.SendTimeoutSeconds > 0, "Duel runtime timers must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton<MatchRuntime>();
builder.Services.AddSingleton<IMatchRuntime>(services => services.GetRequiredService<MatchRuntime>());
builder.Services.AddHostedService<DuelExpiryService>();

var app = builder.Build();
if (recovering)
{
    await using var recoveryApp = app;
    Environment.ExitCode = await RecoveryCommand.RunAsync(app.Services.GetRequiredService<AccountService>(), Guid.Parse(args[1]));
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapControllers();
app.MapBlazorHub();
app.MapHub<GameHub>("/gamehub").RequireAuthorization(GameCredential.Scheme);
app.MapAccountEndpoints();

var protectedForms = app.MapGroup("").RequireAuthorization().AddEndpointFilter<FormProtection>()
    .AddEndpointFilter(async (context, next) =>
    {
        try { return await next(context); }
        catch (DeckUnavailableException) { return Results.NotFound(); }
    });

protectedForms.MapPost("/decks/create", async (HttpContext context, IDeckService decks) =>
{
    var userId = SessionIdentity.UserIdFrom(context.User);
    try
    {
        var deck = await decks.CreateDeckAsync(userId);
        return Results.LocalRedirect($"/deckbuilder/{deck.Id}");
    }
    catch (DeckLimitReachedException) { return Results.LocalRedirect("/decks"); }
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/add", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    if (Guid.TryParse(form["cardId"], out var cardId))
        await decksSvc.AddCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/remove", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    if (Guid.TryParse(form["cardId"], out var cardId))
        await decksSvc.RemoveCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/rename", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    var name = form["name"].ToString() ?? "";
    if (!string.IsNullOrWhiteSpace(name))
        await decksSvc.RenameDeckAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, name);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

// Retired duel forms cannot fall through to the Razor host or mutate state.
protectedForms.MapPost("/battle/{code}/{operation}", () => Results.StatusCode(StatusCodes.Status410Gone));

app.MapFallbackToPage("/_Host");

app.Run();

public partial class Program { }
