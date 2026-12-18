using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Services;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal static class DuelCommandRules
{
    public static bool IsValid(DuelCommand command)
    {
        var action = command.Action;
        if (action == DuelAction.None || !Enum.IsDefined(action) || !Enum.IsDefined(command.Zone) ||
            !Enum.IsDefined(command.DeckPosition) || command.Quantity != 1 || command.Target is < 0 or > 2)
            return false;

        var move = action == DuelAction.Move;
        var view = action == DuelAction.View;
        var fieldPlacement = move && DuelZones.IsField(command.Zone);
        var requiresReference = action is DuelAction.SelectDeck or DuelAction.Move or DuelAction.Flip or DuelAction.Position or
            DuelAction.Reveal or DuelAction.Approve or DuelAction.Decline or DuelAction.Cancel or DuelAction.EndView;
        var takesTarget = move || view || action is DuelAction.Draw or DuelAction.Shuffle or DuelAction.Life;
        var takesEnabled = fieldPlacement || action is DuelAction.Flip or DuelAction.Position or DuelAction.Reveal or DuelAction.SetPermission;
        if (requiresReference != (command.Reference != Guid.Empty) || (!takesTarget && command.Target != 0) ||
            (!takesEnabled && command.Enabled) || (!fieldPlacement && command.Defense) ||
            (!move && !view && command.Zone != ZoneType.Hand) ||
            (command.DeckPosition != DeckPosition.Top && (!move || command.Zone != ZoneType.Deck)) ||
            (fieldPlacement ? command.Slot < 0 || command.Slot >= DuelZones.Slots(command.Zone) : command.Slot != 0) ||
            (action != DuelAction.Life && command.Delta != 0))
            return false;

        if (view && command.Target == 0) return false;
        if (command.Selection is not { } selection) return true;
        return view && selection.Length is > 0 and <= 2 * DeckRules.MaxCards &&
            !selection.Contains(Guid.Empty) && selection.Distinct().Count() == selection.Length;
    }
}
