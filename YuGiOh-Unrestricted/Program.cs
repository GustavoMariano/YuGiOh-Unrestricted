using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Hubs;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Services;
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
builder.Services.AddControllers();
builder.Services.AddHttpClient();
builder.AddGameAuthentication();

builder.Services.AddDbContextFactory<GameDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=game.db"));

builder.Services.AddScoped<ICardService, CardService>();
builder.Services.AddScoped<IDeckService, DeckService>();

builder.Services.AddSingleton<IMatchRuntime, MatchRuntime>();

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

var protectedForms = app.MapGroup("").RequireAuthorization().AddEndpointFilter<FormProtection>();

protectedForms.MapPost("/decks/create", async (HttpContext context, IDeckService decks) =>
{
    var userId = SessionIdentity.UserIdFrom(context.User);
    var existing = await decks.GetUserDecksAsync(userId);
    if (existing.Count >= DeckRules.MaxDecksPerUser)
        return Results.LocalRedirect("/decks");

    var deck = await decks.CreateDeckAsync(userId, $"Deck {existing.Count + 1}");
    return Results.LocalRedirect($"/deckbuilder/{deck.Id}");
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/add", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    if (Guid.TryParse(form["cardId"], out var cardId))
        await decksSvc.AddCopyAsync(deckId, cardId);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/remove", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    if (Guid.TryParse(form["cardId"], out var cardId))
        await decksSvc.RemoveCopyAsync(deckId, cardId);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

protectedForms.MapPost("/deckbuilder/{deckId:guid}/rename", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
{
    var form = await req.ReadFormAsync();
    var name = form["name"].ToString() ?? "";
    if (!string.IsNullOrWhiteSpace(name))
        await decksSvc.RenameDeckAsync(deckId, name);
    return Results.Redirect($"/deckbuilder/{deckId}");
});

protectedForms.MapPost("/battle/{code}/select-deck", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var deckIdStr = form["deckId"].ToString();
    if (Guid.TryParse(deckIdStr, out var deckId))
        await runtime.SelectDeckAsync(code, SessionIdentity.UserIdFrom(req.HttpContext.User), deckId);
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/ready", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    await runtime.SetReadyAsync(code, SessionIdentity.UserIdFrom(req.HttpContext.User));
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/draw", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    await runtime.DrawOneAsync(code, SessionIdentity.UserIdFrom(req.HttpContext.User));
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/reveal", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var cardId = form["cardId"].ToString();
    var revealStr = form["reveal"].ToString();
    if (!string.IsNullOrWhiteSpace(cardId) && bool.TryParse(revealStr, out var reveal))
        await runtime.RevealAsync(code, cardId, reveal);
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/facedown", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var cardId = form["cardId"].ToString();
    var fdStr = form["faceDown"].ToString();

    if (!string.IsNullOrWhiteSpace(cardId) && bool.TryParse(fdStr, out var fd))
    {
        await runtime.SetFaceDownAsync(code, cardId, fd);

        if (!fd)
            await runtime.RevealAsync(code, cardId, true);
        else
            await runtime.RevealAsync(code, cardId, false);
    }

    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/defense", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var cardId = form["cardId"].ToString();
    var defStr = form["defense"].ToString();
    if (!string.IsNullOrWhiteSpace(cardId) && bool.TryParse(defStr, out var def))
        await runtime.SetDefenseAsync(code, cardId, def);
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/move", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var cardId = form["cardId"].ToString();
    var targetUserStr = form["targetUserId"].ToString();
    var zoneStr = form["zone"].ToString();
    var indexStr = form["index"].ToString();
    var deckPosStr = form["deckPos"].ToString();

    var fdStr = form["faceDown"].ToString();
    var defStr = form["defense"].ToString();

    if (string.IsNullOrWhiteSpace(cardId)) return Results.NoContent();
    if (!Guid.TryParse(targetUserStr, out var targetUserId)) return Results.NoContent();

    var zone = Enum.TryParse<ZoneType>(zoneStr, true, out var z) ? z : ZoneType.Hand;
    var idx = int.TryParse(indexStr, out var i) ? i : 0;
    var dpos = Enum.TryParse<DeckPosition>(deckPosStr, true, out var dp) ? dp : DeckPosition.Top;

    var fd = bool.TryParse(fdStr, out var fdTmp) ? fdTmp : false;
    var def = bool.TryParse(defStr, out var defTmp) ? defTmp : false;

    await runtime.MoveCardAsync(code, cardId, targetUserId, zone, idx, dpos);

    await runtime.SetFaceDownAsync(code, cardId, fd);
    await runtime.SetDefenseAsync(code, cardId, def);

    switch (zone)
    {
        case ZoneType.FieldMonster:
        case ZoneType.FieldSpellTrap:
        case ZoneType.FieldMagic:
            await runtime.RevealAsync(code, cardId, !fd);
            break;

        case ZoneType.Graveyard:
            await runtime.SetFaceDownAsync(code, cardId, false);
            await runtime.RevealAsync(code, cardId, true);
            break;

        case ZoneType.Hand:
            await runtime.RevealAsync(code, cardId, false);
            break;

        case ZoneType.Deck:
            await runtime.SetFaceDownAsync(code, cardId, true);
            await runtime.RevealAsync(code, cardId, false);
            break;
    }

    var returnTo = form["returnTo"].ToString();
    if (RedirectHttpResult.IsLocalUrl(returnTo))
        return Results.LocalRedirect(returnTo);

    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/shuffle", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    await runtime.ShuffleDeckAsync(code, SessionIdentity.UserIdFrom(req.HttpContext.User));
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/lp", async (string code, HttpRequest req, IMatchRuntime runtime) =>
{
    var form = await req.ReadFormAsync();
    var targetUserStr = form["targetUserId"].ToString();
    var deltaStr = form["delta"].ToString();
    if (Guid.TryParse(targetUserStr, out var uid) && int.TryParse(deltaStr, out var delta))
        await runtime.AdjustLifeAsync(code, uid, delta);
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/coin-shared", async (string code, IMatchRuntime runtime) =>
{
    await runtime.TossCoinSharedAsync(code);
    return Results.NoContent();
});

protectedForms.MapPost("/battle/{code}/dice-shared", async (string code, IMatchRuntime runtime) =>
{
    await runtime.RollDiceSharedAsync(code);
    return Results.NoContent();
});

app.MapFallbackToPage("/_Host");

app.Run();

public partial class Program { }
