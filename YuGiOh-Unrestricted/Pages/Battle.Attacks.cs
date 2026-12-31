using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;

namespace YuGiOh_Unrestricted.Pages;

public partial class Battle
{
    private ((int Seat, ZoneType Zone, Guid Reference) Card, long Turn)? attackSource;

    private bool CanAttack((int Seat, ZoneType Zone, Guid Reference) card) =>
        view is { Started: true, Finished: false } board && board.TurnSeat == board.Self.Seat &&
        card.Seat == board.Self.Seat && card.Zone == ZoneType.FieldMonster &&
        FindCard(card) is { FaceDown: false, Defense: false, Details.Type: ECardType.Monster };

    private void ChooseAttack((int Seat, ZoneType Zone, Guid Reference) card)
    {
        if (busy || !CanAttack(card) || view is null) return;
        CloseMenu();
        CloseZone();
        ClosePanel();
        focusAfterRender = "attack";
        attackSource = (card, view.TurnNumber);
    }

    private async Task DeclareAttack(Guid? target)
    {
        if (busy || attackSource is not { } source || !CanAttack(source.Card)) return;
        attackSource = null;
        await Send(new(DuelAction.Attack, Reference: source.Card.Reference, TurnNumber: source.Turn, AttackTarget: target));
    }
}
