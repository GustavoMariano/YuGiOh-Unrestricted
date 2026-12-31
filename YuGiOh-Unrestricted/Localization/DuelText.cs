using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Localization;

public readonly record struct DuelDisplayText(string Value, string Language);

public static class DuelText
{
    public static DuelDisplayText Log(UiText text, DuelLogEntry entry) =>
        Display(text, entry.Text is { } data ? FormatLog(text, data) : null, entry.Message);

    public static DuelDisplayText Permission(UiText text, string player, PermissionView request) =>
        ActionSentence(text, "Duel.Permission", player, request.Action, request.SummaryText,
            $"{player} requested to {request.Summary}.");

    public static DuelDisplayText SharedView(UiText text, string player, SharedView view) =>
        ActionSentence(text, "Duel.SharedView", player, DuelAction.View, view.SummaryText, $"{player} can {view.Summary}.");

    private static DuelDisplayText Display(UiText text, string? localized, string fallback) =>
        localized is null ? new(fallback, "en") : new(localized, text.Language);

    private static DuelDisplayText ActionSentence(UiText text, string key, string player, DuelAction action,
        DuelSummaryText? data, string fallback) =>
        Display(text, FormatAction(text, action, data) is { } phrase ? text.Resource(key, player, phrase) : null, fallback);

    private static string? FormatLog(UiText text, DuelLogText data) => data.Id switch
    {
        DuelLogTextId.LifeChanged when data.TargetPlayer is { Length: > 0 } target &&
            data.LifeBefore is { } before && data.LifeAfter is { } after =>
            text.Resource("Duel.Log.TargetLifeChanged", target, before, after),
        DuelLogTextId.LifeChanged when data.LifeBefore is { } before && data.LifeAfter is { } after =>
            text.Resource("Duel.Log.LifeChanged", before, after),
        DuelLogTextId.TurnStarted when data.TurnNumber is > 0 =>
            text.Resource("Duel.Log.TurnStarted", data.TurnNumber),
        DuelLogTextId.AttackDeclared when data.AttackerSlot is { } attacker && data.TargetPlayer is { } defender =>
            data.TargetSlot is { } slot ? text.Resource("Duel.Log.Attack", attacker + 1, defender, slot + 1)
                : text.Resource("Duel.Log.DirectAttack", attacker + 1, defender),
        DuelLogTextId.CoinHeads => text.Resource("Duel.Log.Coin", text["Heads"]),
        DuelLogTextId.CoinTails => text.Resource("Duel.Log.Coin", text["Tails"]),
        DuelLogTextId.DiceRolled when data.Roll is >= 1 and <= 6 =>
            text.Resource("Duel.Log.DiceRolled", data.Roll),
        DuelLogTextId.PermissionRequested when FormatAction(text, data.Action, data.Summary) is { } request =>
            text.Resource("Duel.Log.PermissionRequested", request),
        DuelLogTextId.ActionCompleted when FormatAction(text, data.Action, data.Summary) is { } completed =>
            text.Resource(data.FaceDown switch
            {
                true => "Duel.Log.ActionCompleted.FaceDown",
                false => "Duel.Log.ActionCompleted.FaceUp",
                _ => "Duel.Log.ActionCompleted"
            }, completed),
        DuelLogTextId.SharedViewOpened when data.Count is > 0 && ZonePhrase(text, "In", data.Zone) is { } zone =>
            text.Resource(WithPlural("Duel.Log.SharedViewOpened", data.Count.Value), data.Count, zone),
        _ => text.Resource($"Duel.Static.{data.Id}")
    };

    private static string? FormatAction(UiText text, DuelAction? action, DuelSummaryText? data)
    {
        if (data is null || string.IsNullOrWhiteSpace(data.Player)) return null;
        return action switch
        {
            DuelAction.Draw when data.Count is > 1 => text.Resource("Duel.Action.Draw.Many", data.Count, data.Player),
            DuelAction.Draw or DuelAction.Shuffle => text.Resource($"Duel.Action.{action}", data.Player),
            DuelAction.Move when !string.IsNullOrWhiteSpace(data.DestinationPlayer) &&
                ZonePhrase(text, "From", data.Zone, data.Player) is { } from &&
                ZonePhrase(text, "To", data.DestinationZone, data.DestinationPlayer) is { } to =>
                data.Count is > 1 ? text.Resource("Duel.Action.Move.Many", data.Count, from, to)
                    : text.Resource("Duel.Action.Move", from, to),
            DuelAction.Flip or DuelAction.Position or DuelAction.Reveal
                when ZonePhrase(text, "In", data.Zone, data.Player) is { } zone =>
                text.Resource($"Duel.Action.{action}", zone),
            DuelAction.View when data.Count is > 0 && ZonePhrase(text, "In", data.Zone, data.Player) is { } zone =>
                text.Resource(WithPlural("Duel.Action.View", data.Count.Value), data.Count, zone),
            _ => null
        };
    }

    private static string WithPlural(string key, int count) => count == 1 ? $"{key}.One" : $"{key}.Many";

    private static string? ZonePhrase(UiText text, string preposition, ZoneType? zone, string? player = null)
    {
        if (zone is null || text.Resource($"Duel.Zone.{zone}") is not { } name) return null;
        var noun = player is null ? text.Resource("Duel.Zone.Unowned", name) : text.Resource("Duel.Zone.Owned", player, name);
        if (noun is null) return null;
        return text.Resource($"Duel.Zone.{preposition}.{(zone == ZoneType.Hand ? "Feminine" : "Masculine")}", noun);
    }
}
