using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Pages;

public partial class Battle
{
    private static readonly (ZoneType Zone, string Label)[] GroupDestinations =
    [
        (ZoneType.Hand, "Move group to hand"), (ZoneType.Graveyard, "Move group to graveyard"),
        (ZoneType.Deck, "Move group to deck"), (ZoneType.ExtraDeck, "Move group to Extra Deck"), (ZoneType.Banished, "Banish selected cards")
    ];
    private ElementReference battleRoot;
    private IJSObjectReference? gestures;
    private DotNetObjectReference<Battle>? gestureCallbacks;
    private (int Seat, ZoneType Zone, Guid Reference)? hoverCard;
    private (int Seat, ZoneType Zone, Guid Reference)? menuCard;
    private (double X, double Y)? menuPosition;
    private (int Seat, ZoneType Zone, int Slot)? placementTarget;
    private bool anchorPlacement;
    private (Guid View, int Index)? sharedDetail;
    private bool multiple;
    private (int Seat, ZoneType Zone)? groupSource;
    private readonly List<Guid> group = [];
    private int drawAmount = 2;
    private string? interactionNotice;

    private bool DirectPlacement => !multiple && selected is { Zone: not ZoneType.Banished } && SelectedCard is not null;
    private (int Seat, ZoneType Zone)? MoveSource => multiple ? groupSource :
        selected is { } card && SelectedCard is not null ? (card.Seat, card.Zone) : null;
    private bool CanTarget((int Seat, ZoneType Zone) target) => view is not null && MoveSource is { } source &&
        (!multiple || (group.Count >= 2 && !DuelZones.IsField(target.Zone))) && DuelZones.CanMove(source.Zone, target.Zone) &&
        target.Seat == DuelZones.MoveSeat(view.Self.Seat, source.Seat, target.Zone);

    private string DragTargets((int Seat, ZoneType Zone) source) => view is null ? "" :
        string.Join(' ', Enum.GetValues<ZoneType>().Where(zone => DuelZones.CanMove(source.Zone, zone))
            .Select(zone => $"{DuelZones.MoveSeat(view.Self.Seat, source.Seat, zone)}:{(int)zone}"));
    private CardDetails? SharedDetail => sharedDetail is { } detail &&
        view?.Views.FirstOrDefault(item => item.Id == detail.View)?.Cards is { } cards && detail.Index < cards.Length
        ? cards[detail.Index] : null;
    private CardDetails? HoverDetail => selected is null && sharedDetail is null &&
        (openZone is null || openZone.Value.Zone is ZoneType.Banished or ZoneType.ExtraDeck) ? FindCard(hoverCard)?.Details : null;

    private DuelCardView? FindCard((int Seat, ZoneType Zone, Guid Reference)? key) =>
        key is { } current && Player(current.Seat) is { } player
            ? Array.Find(Cards(player, current.Zone), card => card.Reference == current.Reference) : null;

    private void InspectShared((Guid View, int Index) detail)
    {
        if (detail.Index < 0) return;
        CloseZone();
        sharedDetail = detail;
        if (SharedDetail is null) { sharedDetail = null; return; }
        OpenPanel(MobilePanel.Inspector);
    }

    private void SelectBoardCard((int Seat, ZoneType Zone, Guid Reference) card)
    {
        if (multiple) { SelectGroup(card); return; }
        if (selected == card && mobilePanel != MobilePanel.Inspector)
        {
            OpenPanel(MobilePanel.Inspector);
            return;
        }
        openZone = null;
        chosen.Clear();
        if (SetSelection(card) && mobilePanel != MobilePanel.None) ClosePanel();
    }

    private bool SetSelection((int Seat, ZoneType Zone, Guid Reference) card)
    {
        if (FindCard(card) is null) return false;
        attackSource = null;
        selected = card;
        sharedDetail = null;
        placing = false;
        placementTarget = null;
        return true;
    }

    private Task VisitZone((int Seat, ZoneType Zone) target)
    {
        if (CanTarget(target)) return Place((target.Seat, target.Zone, 0));
        ShowZone(target);
        return Task.CompletedTask;
    }

    private void ToggleMultiple()
    {
        ClearGroup();
        CloseZone();
        if (mobilePanel != MobilePanel.None) ClosePanel();
        multiple = !multiple;
    }

    private void SelectGroup((int Seat, ZoneType Zone, Guid Reference) card)
    {
        if (busy || card.Zone == ZoneType.Banished || FindCard(card) is null) return;
        var origin = (card.Seat, card.Zone);
        if (groupSource is { } source && source != origin)
        {
            interactionNotice = "Select cards from the same zone.";
            return;
        }
        interactionNotice = null;
        groupSource = origin;
        if (!group.Remove(card.Reference)) group.Add(card.Reference);
        if (group.Count == 0) groupSource = null;
    }

    private void ClearGroup()
    {
        groupSource = null;
        group.Clear();
        interactionNotice = null;
        placementTarget = null;
    }

    private Task MoveTo(ZoneType zone)
    {
        if (view is null || MoveSource is not { } source) return Task.CompletedTask;
        return Place((DuelZones.MoveSeat(view.Self.Seat, source.Seat, zone), zone, 0));
    }

    private Task Place((int Seat, ZoneType Zone, int Slot) target)
    {
        if (!CanSend || busy || MoveSource is not { } source || !CanTarget((target.Seat, target.Zone)) ||
            !DestinationAvailable(target)) return Task.CompletedTask;
        var sameField = source == (target.Seat, target.Zone) &&
            target.Zone is ZoneType.FieldMonster or ZoneType.FieldSpellTrap;
        if (sameField && SelectedCard is { } card)
            return ExecuteMove(target, card.FaceDown, card.Defense);

        if (target.Zone is ZoneType.FieldMonster or ZoneType.FieldSpellTrap ||
            (target.Zone == ZoneType.Deck && !DuelZones.TopOnly(source.Zone)))
        {
            CloseMenu();
            placementTarget = target;
            anchorPlacement = true;
            mobilePanel = MobilePanel.None;
            focusAfterRender = null;
            return Task.CompletedTask;
        }
        return ExecuteMove(target);
    }

    private Task ConfirmPlacement(bool faceDown = false, DeckPosition position = DeckPosition.Top)
    {
        if (placementTarget is not { } target) return Task.CompletedTask;
        return ExecuteMove(target, faceDown, faceDown && target.Zone == ZoneType.FieldMonster, position);
    }

    private async Task ExecuteMove((int Seat, ZoneType Zone, int Slot) target, bool faceDown = false, bool defense = false,
        DeckPosition position = DeckPosition.Top)
    {
        CloseMenu();
        if (busy || !CanSend || !CanTarget((target.Seat, target.Zone)) || !DestinationAvailable(target)) return;
        await Send(new(DuelAction.Move, Target: target.Seat, Reference: multiple ? Guid.Empty : selected!.Value.Reference,
            Zone: target.Zone, Slot: target.Slot, DeckPosition: position, Enabled: faceDown, Defense: defense,
            Selection: multiple ? [.. group] : null));
        ClearGroup();
        multiple = false;
        CloseCard();
        if (openZone is null && mobilePanel == MobilePanel.Inspector) ClosePanel();
    }

    private void UpdateInteractions()
    {
        if (sharedDetail is not null && SharedDetail is null)
        {
            sharedDetail = null;
            if (mobilePanel == MobilePanel.Inspector) ClosePanel();
        }
        if (menuCard is not null && FindCard(menuCard) is null) CloseMenu();
        if (placementTarget is { } target && !DestinationAvailable(target)) CloseMenu();
        if (hoverCard is not null && FindCard(hoverCard) is null) hoverCard = null;
        if (groupSource is { } source && group.Any(reference => FindCard((source.Seat, source.Zone, reference)) is null))
        {
            ClearGroup();
            interactionNotice = "The selected cards changed. Select them again.";
        }
    }

    private void ResetInteractions()
    {
        multiple = false;
        ClearGroup();
        sharedDetail = null;
        hoverCard = null;
        CloseMenu();
    }

    private void CloseMenu()
    {
        menuCard = null;
        menuPosition = null;
        placementTarget = null;
        anchorPlacement = false;
    }

    private void MenuDetails()
    {
        if (menuCard is not { } card) return;
        CloseMenu();
        if (SetSelection(card)) OpenPanel(MobilePanel.Inspector);
    }

    private void MenuMove()
    {
        if (menuCard is not { } card) return;
        CloseMenu();
        if (SetSelection(card)) ChooseSlot();
    }

    private async Task MenuMoveTo(ZoneType zone)
    {
        if (menuCard is not { } card) return;
        CloseMenu();
        if (SetSelection(card)) await MoveTo(zone);
    }

    private async Task MenuAction(DuelAction action)
    {
        if (menuCard is not { } card) return;
        CloseMenu();
        await ChangeCard(card, action);
    }

    private async Task ChangeCard((int Seat, ZoneType Zone, Guid Reference) card, DuelAction action)
    {
        if (!DuelZones.CanManipulate(card.Zone, action) || FindCard(card) is not { } current) return;
        var enabled = action switch
        {
            DuelAction.Flip => !current.FaceDown,
            DuelAction.Position => !current.Defense,
            DuelAction.Reveal => !current.Published,
            _ => false
        };
        await Send(new(action, Reference: card.Reference, Enabled: enabled));
    }

    [JSInvokable]
    public async Task CardGesture(string action, string? cardKey, string? targetKey, double x, double y)
    {
        if (disposed || view is not { Started: true, Finished: false }) return;
        if (action == "close") CloseMenu();
        else if (action == "leave") hoverCard = null;
        else if (TryCardKey(cardKey, out var card) && FindCard(card) is { } projected)
        {
            if (action == "hover" && !multiple && selected is null && menuCard is null && placementTarget is null && projected.Details is not null)
                hoverCard = card;
            else if (action == "menu" && !multiple && CanSend)
            {
                CloseMenu();
                hoverCard = null;
                menuCard = card;
                menuPosition = (x, y);
            }
            else if (action == "drop" && !multiple && !busy && TryDestination(targetKey, out var target) &&
                view is not null && DuelZones.CanMove(card.Zone, target.Zone) &&
                target.Seat == DuelZones.MoveSeat(view.Self.Seat, card.Seat, target.Zone) &&
                (selected == card || SetSelection(card)))
                await Place(target);
        }
        StateHasChanged();
    }

    private static bool TryCardKey(string? key, out (int Seat, ZoneType Zone, Guid Reference) card)
    {
        card = default;
        var parts = key?.Split(':');
        if (parts is not { Length: 3 } || !int.TryParse(parts[0], out var seat) ||
            !int.TryParse(parts[1], out var zone) || !Enum.IsDefined((ZoneType)zone) ||
            !Guid.TryParse(parts[2], out var reference)) return false;
        card = (seat, (ZoneType)zone, reference);
        return true;
    }

    private static bool TryDestination(string? key, out (int Seat, ZoneType Zone, int Slot) target)
    {
        target = default;
        var parts = key?.Split(':');
        if (parts is not { Length: 3 } || !int.TryParse(parts[0], out var seat) ||
            !int.TryParse(parts[1], out var rawZone) || !Enum.IsDefined((ZoneType)rawZone) ||
            !int.TryParse(parts[2], out var slot)) return false;
        target = (seat, (ZoneType)rawZone, slot);
        return true;
    }

    private bool DestinationAvailable((int Seat, ZoneType Zone, int Slot) target)
    {
        if (Player(target.Seat) is not { } player) return false;
        var slot = target.Slot;
        return target.Zone switch
        {
            ZoneType.FieldMonster => slot >= 0 && slot < player.Monsters.Length && player.Monsters[slot] is null,
            ZoneType.FieldSpellTrap => slot >= 0 && slot < player.Spells.Length && player.Spells[slot] is null,
            ZoneType.FieldMagic => slot == 0 && player.Field is null,
            ZoneType.Hand or ZoneType.Deck or ZoneType.ExtraDeck or ZoneType.Graveyard or ZoneType.Banished => slot == 0,
            _ => false
        };
    }

    private async Task BindGesturesAsync(bool firstRender)
    {
        try
        {
            if (firstRender)
            {
                gestures = await JS.InvokeAsync<IJSObjectReference>("import", "./js/duel-interactions.js");
                gestureCallbacks = DotNetObjectReference.Create(this);
                await gestures.InvokeVoidAsync("attach", battleRoot, gestureCallbacks);
            }
            if (anchorPlacement && placementTarget is { } target && gestures is not null)
            {
                anchorPlacement = false;
                await gestures.InvokeVoidAsync("positionAtTarget", battleRoot, $"{target.Seat}:{(int)target.Zone}:{target.Slot}");
            }
            else if (menuPosition is { } position && gestures is not null)
            {
                menuPosition = null;
                await gestures.InvokeVoidAsync("position", battleRoot, position.X, position.Y);
            }
        }
        catch (JSDisconnectedException) { }
    }

    private async Task DetachGesturesAsync()
    {
        try
        {
            if (gestures is not null)
            {
                await gestures.InvokeVoidAsync("detach", battleRoot);
                await gestures.DisposeAsync();
            }
        }
        catch (JSDisconnectedException) { }
        finally { gestureCallbacks?.Dispose(); }
    }
}
