using Microsoft.AspNetCore.Components;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Pages;

public partial class Battle
{
    [Parameter] public string? Code { get; set; }
    [SupplyParameterFromQuery(Name = "code")] public string? QueryCode { get; set; }

    private DuelView? view;
    private List<DeckSummary> decks = [];
    private string? feedback;
    private bool placing;
    private bool faceDown;
    private bool defense;
    private bool confirmEnd;
    private DeckPosition deckPosition = DeckPosition.Top;
    private (int Seat, ZoneType Zone)? openZone;
    private (int Seat, ZoneType Zone, Guid Reference)? selected;
    private readonly HashSet<Guid> chosen = [];

    private void ResetBoard()
    {
        view = null;
        feedback = null;
        decks = [];
        confirmEnd = false;
        CloseZone();
    }

    private void ApplyBoard(DuelView snapshot)
    {
        view = snapshot with { Log = [] };
        if (SelectedCard is null) CloseCard();
        if (openZone is { } area && Player(area.Seat) is { } player)
            chosen.IntersectWith(Cards(player, area.Zone).Where(card => card.Details is null).Select(card => card.Reference));
    }

    private DuelPlayerView? Player(int seat) => view?.Self.Seat == seat ? view.Self : view?.Opponent?.Seat == seat ? view.Opponent : null;
    private string SeatName(int seat) => Player(seat)?.Name ?? $"Player {seat}";
    private static DuelCardView[] Cards(DuelPlayerView player, ZoneType zone) => zone switch
    {
        ZoneType.Hand => player.Hand, ZoneType.Deck => player.Deck, ZoneType.Graveyard => player.Graveyard,
        ZoneType.FieldMonster => player.Monsters.OfType<DuelCardView>().ToArray(),
        ZoneType.FieldSpellTrap => player.Spells.OfType<DuelCardView>().ToArray(),
        ZoneType.FieldMagic when player.Field is not null => [player.Field], _ => []
    };
    private DuelCardView? SelectedCard => selected is { } key && Player(key.Seat) is { } player
        ? Array.Find(Cards(player, key.Zone), card => card.Reference == key.Reference) : null;

    private void ShowZone((int Seat, ZoneType Zone) area) { OpenZone(area); CloseCard(); }
    private void OpenZone((int Seat, ZoneType Zone) area) { openZone = area; chosen.Clear(); }
    private void ShowCard((int Seat, ZoneType Zone, Guid Reference) card) { selected = card; placing = false; faceDown = defense = false; }
    private void CloseZone() { openZone = null; chosen.Clear(); CloseCard(); }
    private void CloseCard() { selected = null; placing = false; }
    private void SelectReference(Guid reference, ChangeEventArgs e)
    {
        if (e.Value is true) chosen.Add(reference);
        else chosen.Remove(reference);
    }

    private Task TogglePermission(ChangeEventArgs e) => Send(new(DuelAction.SetPermission, Enabled: e.Value is true));
    private Task ViewZone((int Seat, ZoneType Zone) area, Guid[]? selection) => Send(new(DuelAction.View, Target: area.Seat, Zone: area.Zone, Selection: selection));
    private Task Place((int Seat, ZoneType Zone, int Slot) target) => Move(target.Seat, target.Zone, target.Slot);
    private async Task Move(int seat, ZoneType zone, int slot = 0)
    {
        if (selected is not { } card) return;
        var field = DuelZones.IsField(zone);
        await Send(new(DuelAction.Move, Target: seat, Reference: card.Reference, Zone: zone, Slot: slot,
            DeckPosition: zone == ZoneType.Deck ? deckPosition : DeckPosition.Top, Enabled: field && faceDown, Defense: field && defense));
        CloseCard();
    }
}
