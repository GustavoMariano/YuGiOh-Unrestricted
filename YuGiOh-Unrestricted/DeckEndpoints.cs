using Microsoft.AspNetCore.WebUtilities;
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

        forms.MapPost("/decks/random", GenerateDeckAsync);
        forms.MapPost("/decks/{deckId:guid}/delete", async (Guid deckId, HttpContext context, IDeckService decks) =>
        {
            await decks.DeleteDeckAsync(SessionIdentity.UserIdFrom(context.User), deckId, context.RequestAborted);
            return Results.LocalRedirect("/decks");
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/add", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            if (Guid.TryParse(form["cardId"], out var cardId))
                await decksSvc.AddCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId, form["section"] == "extra");
            return Results.LocalRedirect(DeckEditorUrl.AfterEdit(deckId, req.Query));
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/remove", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            if (Guid.TryParse(form["cardId"], out var cardId))
                await decksSvc.RemoveCopyAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, cardId, form["section"] == "extra");
            return Results.LocalRedirect(DeckEditorUrl.AfterEdit(deckId, req.Query));
        });

        forms.MapPost("/deckbuilder/{deckId:guid}/rename", async (Guid deckId, HttpRequest req, IDeckService decksSvc) =>
        {
            var form = await req.ReadFormAsync();
            var name = form["name"].ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(name))
                await decksSvc.RenameDeckAsync(SessionIdentity.UserIdFrom(req.HttpContext.User), deckId, name);
            return Results.LocalRedirect(DeckEditorUrl.AfterEdit(deckId, req.Query));
        });
    }

    private static async Task<IResult> GenerateDeckAsync(HttpContext context, IDeckService decks)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var values = new Dictionary<string, string?> { ["name"] = form["name"].ToString() };
        var counts = new int[4];
        var invalid = false;
        foreach (var category in Enum.GetValues<RandomDeckCategory>())
        {
            var key = category.ToString();
            var input = form[key];
            if (input.Count > 1 || (!string.IsNullOrEmpty(input) && !int.TryParse(input, out counts[(int)category])))
                invalid = true;
            values[key] = counts[(int)category].ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        IResult ReturnToForm(string reason)
        {
            values["error"] = reason;
            return Results.LocalRedirect(QueryHelpers.AddQueryString("/decks/random", values));
        }

        if (invalid) return ReturnToForm("composition");
        try
        {
            var name = values["name"];
            var deck = await decks.GenerateDeckAsync(SessionIdentity.UserIdFrom(context.User),
                new(counts[0], counts[1], counts[2], counts[3]), string.IsNullOrWhiteSpace(name) ? null : name);
            return Results.LocalRedirect($"/deckbuilder/{deck.Id}");
        }
        catch (InvalidDeckCompositionException) { return ReturnToForm("composition"); }
        catch (DeckLimitReachedException) { return ReturnToForm("limit"); }
        catch (InsufficientDeckCardsException failure)
        {
            values["category"] = failure.Category.ToString();
            values["requested"] = failure.Requested.ToString(System.Globalization.CultureInfo.InvariantCulture);
            values["available"] = failure.Available.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return ReturnToForm("availability");
        }
    }
}
