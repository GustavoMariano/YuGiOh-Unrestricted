using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted;

internal static class DeckEndpoints
{
    public static void MapDeckEndpoints(this RouteGroupBuilder forms)
    {
        forms.MapPost("/decks/create", async (HttpContext context, IDeckService decks) =>
        {
            var userId = SessionIdentity.UserIdFrom(context.User);
            try
            {
                var deck = await decks.CreateDeckAsync(userId);
                return Results.LocalRedirect($"/deckbuilder/{deck.Id}");
            }
            catch (DeckLimitReachedException) { return Results.LocalRedirect("/decks"); }
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/add", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            if (Guid.TryParse(form["cardId"], out var cardId))
                await decksSvc.AddCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId);
            return Results.Redirect($"/deckbuilder/{deckId}");
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/remove", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            if (Guid.TryParse(form["cardId"], out var cardId))
                await decksSvc.RemoveCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId);
            return Results.Redirect($"/deckbuilder/{deckId}");
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/rename", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            var name = form["name"].ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(name))
                await decksSvc.RenameDeckAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, name);
            return Results.Redirect($"/deckbuilder/{deckId}");
        });
    }
}
