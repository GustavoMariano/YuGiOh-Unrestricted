using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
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
    private bool confirmEnd;
    private (int Seat, ZoneType Zone)? openZone;
    private (int Seat, ZoneType Zone, Guid Reference)? selected;
    private readonly HashSet<Guid> chosen = [];
    private enum MobilePanel { None, Inspector, Activity }
    private MobilePanel mobilePanel;
    private string? focusAfterRender;

    private void ResetBoard()
    {
        view = null;
        feedback = null;
        decks = [];
        confirmEnd = false;
        mobilePanel = MobilePanel.None;
        focusAfterRender = null;
        CloseZone();
        ResetInteractions();
    }

    private void ApplyBoard(DuelView snapshot)
    {
        view = snapshot with { Log = [] };
        if (attackSource is { } source && (snapshot.TurnNumber != source.Turn || !CanAttack(source.Card)))
            attackSource = null;
        if (selected is not null && SelectedCard is null) CloseCard();
        UpdateInteractions();
        if (openZone is { } area && Player(area.Seat) is { } player)
            chosen.IntersectWith(Cards(player, area.Zone).Where(card => card.Details is null).Select(card => card.Reference));
    }

    private DuelPlayerView? Player(int seat) => view?.Self.Seat == seat ? view.Self : view?.Opponent?.Seat == seat ? view.Opponent : null;
    private string ReadyLabel(bool ready) => Text[ready ? "Ready" : "Not ready"];

    private string ZoneLabel(ZoneType zone) => Text[zone switch
    {
        ZoneType.Hand => "Hand", ZoneType.Deck => "Deck", ZoneType.Graveyard => "Graveyard",
        ZoneType.ExtraDeck => "Extra Deck",
        ZoneType.Banished => "Banished cards",
        ZoneType.FieldMonster => "Monsters", ZoneType.FieldSpellTrap => "Spells & traps",
        ZoneType.FieldMagic => "Field", _ => "Zone"
    }];
    private static DuelCardView[] Cards(DuelPlayerView player, ZoneType zone) => zone switch
    {
        ZoneType.Hand => player.Hand, ZoneType.Deck => player.Deck, ZoneType.Graveyard => player.Graveyard,
        ZoneType.ExtraDeck => player.ExtraDeck,
        ZoneType.Banished => player.Banished,
        ZoneType.FieldMonster => player.Monsters.OfType<DuelCardView>().ToArray(),
        ZoneType.FieldSpellTrap => player.Spells.OfType<DuelCardView>().ToArray(),
        ZoneType.FieldMagic when player.Field is not null => [player.Field], _ => []
    };
    private DuelCardView? SelectedCard => FindCard(selected);

    private void ShowZone((int Seat, ZoneType Zone) area)
    {
        OpenZone(area);
        sharedDetail = null;
        hoverCard = null;
        CloseCard();
        OpenPanel(MobilePanel.Inspector);
    }
    private void OpenZone((int Seat, ZoneType Zone) area) { openZone = area; chosen.Clear(); }
    private void ShowCard((int Seat, ZoneType Zone, Guid Reference) card)
    {
        if (multiple && card.Zone != ZoneType.Banished) { SelectGroup(card); return; }
        if (!SetSelection(card)) return;
        OpenPanel(MobilePanel.Inspector);
    }
    private void CloseZone() { openZone = null; chosen.Clear(); sharedDetail = null; hoverCard = null; CloseCard(); }
    private void CloseCard() { selected = null; placing = false; placementTarget = null; attackSource = null; }

    private void ChooseSlot()
    {
        placing = true;
        mobilePanel = MobilePanel.None;
        focusAfterRender = "slot";
    }

    private void TogglePanel(MobilePanel panel)
    {
        if (mobilePanel == panel) ClosePanel();
        else OpenPanel(panel);
    }

    private void OpenPanel(MobilePanel panel)
    {
        mobilePanel = panel;
        focusAfterRender = panel == MobilePanel.Inspector ? "inspector" : "activity";
    }

    private void ClosePanel()
    {
        if (mobilePanel == MobilePanel.None) return;
        focusAfterRender = mobilePanel == MobilePanel.Inspector ? "inspector-toggle" : "activity-toggle";
        mobilePanel = MobilePanel.None;
    }

    private void ClosePanelOnEscape(KeyboardEventArgs key)
    {
        if (key.Key == "Escape") ClosePanel();
    }

    private async Task FocusBattleControlAsync()
    {
        if (focusAfterRender is not { } target) return;
        focusAfterRender = null;
        try { await JS.InvokeVoidAsync("unrestricted.focusBattle", target); }
        catch (JSDisconnectedException) { }
    }
    private void SelectReference(Guid reference, ChangeEventArgs e)
    {
        if (e.Value is true) chosen.Add(reference);
        else chosen.Remove(reference);
    }

    private Task TogglePermission(ChangeEventArgs e) => Send(new(DuelAction.SetPermission, Enabled: e.Value is true));
    private Task ViewZone((int Seat, ZoneType Zone) area, Guid[]? selection) => Send(new(DuelAction.View, Target: area.Seat, Zone: area.Zone, Selection: selection));
}
