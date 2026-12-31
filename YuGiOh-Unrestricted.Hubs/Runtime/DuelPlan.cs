using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed record DuelPlan(DuelCommand Command, DuelSeat Actor, DuelSeat Affected, DuelZone Source,
    DuelZone? Destination, DuelCard[] Cards, string Summary, DuelSummaryText SummaryText)
{
    private readonly long _sourceRevision = Source.Revision;
    private readonly long? _destinationRevision = Destination?.Revision;
    private readonly Guid[] _references = Cards.Select(c => c.Reference).ToArray();

    public bool IsCurrent => _sourceRevision == Source.Revision && _destinationRevision == Destination?.Revision && CardsStillPresent;
    public bool CardsStillPresent => Cards.Select(c => c.Reference).SequenceEqual(_references) && Cards.All(Source.Cards.Contains);

    public bool SameAction(DuelPlan other) => Command.Action == other.Command.Action &&
        Source == other.Source && Destination == other.Destination &&
        (Command.Action == DuelAction.Move ? _references.SequenceEqual(other._references) : _references.ToHashSet().SetEquals(other._references)) &&
        (Command.Action switch
        {
            DuelAction.Move => Command.Slot == other.Command.Slot && Command.DeckPosition == other.Command.DeckPosition &&
                Command.Enabled == other.Command.Enabled && Command.Defense == other.Command.Defense,
            DuelAction.Flip or DuelAction.Reveal or DuelAction.Position => Command.Enabled == other.Command.Enabled,
            _ => true
        });

    // The room gate protects the references and revisions captured by this plan.
    public static DuelPlan? Create(List<DuelSeat> seats, DuelSeat actor, DuelCommand cmd)
    {
        var target = cmd.Target == 0 ? actor : seats.Find(s => s.Number == cmd.Target);
        if (target is null) return null;
        var deck = target.Zones[ZoneType.Deck];
        switch (cmd.Action)
        {
            case DuelAction.Draw:
                if (deck.Cards.Count < cmd.Quantity) return null;
                return new(cmd, actor, target, deck, actor.Zones[ZoneType.Hand], deck.Cards.Take(cmd.Quantity).OfType<DuelCard>().ToArray(),
                    cmd.Quantity == 1 ? $"draw one card from {target.Name}'s deck" : $"draw {cmd.Quantity} cards from {target.Name}'s deck",
                    new(target.Name) { Count = cmd.Quantity == 1 ? null : cmd.Quantity });
            case DuelAction.Shuffle:
                return new(cmd, actor, target, deck, null, [], $"shuffle {target.Name}'s deck", new(target.Name));
            case DuelAction.View:
                return PlanView(actor, target, cmd);
            case DuelAction.Move when cmd.Selection is { } selection:
                return PlanGroupMove(seats, actor, cmd, selection);
            case DuelAction.Move or DuelAction.Flip or DuelAction.Position or DuelAction.Reveal:
                foreach (var owner in seats)
                foreach (var zone in owner.Zones.Values)
                {
                    var card = zone.Cards.OfType<DuelCard>().FirstOrDefault(c => c.ReferenceFor(owner == actor, zone.Type) == cmd.Reference);
                    if (card is null) continue;
                    if (cmd.Action == DuelAction.Move) return PlanMove(actor, owner, zone, cmd, [card]);
                    if (!DuelZones.CanManipulate(zone.Type, cmd.Action)) return null;
                    var operation = cmd.Action switch { DuelAction.Flip => "flip a card", DuelAction.Position => "change a card's position", _ => "change a card's visibility" };
                    return new(cmd, actor, owner, zone, null, [card], $"{operation} in {owner.Name}'s {ZoneName(zone.Type)}",
                        new(owner.Name) { Zone = zone.Type });
                }
                break;
        }
        return null;
    }

    private static DuelPlan? PlanGroupMove(List<DuelSeat> seats, DuelSeat actor, DuelCommand command, Guid[] selection)
    {
        foreach (var owner in seats)
        foreach (var zone in owner.Zones.Values)
        {
            var cards = selection.Select(reference => zone.Cards.OfType<DuelCard>()
                .FirstOrDefault(card => card.ReferenceFor(owner == actor, zone.Type) == reference)).OfType<DuelCard>().ToArray();
            if (cards.Length != selection.Length) continue;
            return PlanMove(actor, owner, zone, command, cards);
        }
        return null;
    }

    private static DuelPlan? PlanMove(DuelSeat actor, DuelSeat controller, DuelZone source, DuelCommand command, DuelCard[] cards)
    {
        var destinationSeat = DuelZones.MoveSeat(actor.Number, controller.Number, command.Zone);
        if ((command.Target != 0 && command.Target != destinationSeat) || !DuelZones.CanMove(source.Type, command.Zone) ||
            (command.Zone == ZoneType.Deck && DuelZones.TopOnly(source.Type) && command.DeckPosition != DeckPosition.Top)) return null;

        var target = destinationSeat == actor.Number ? actor : controller;
        var destination = target.Zones[command.Zone];
        if (!destination.CanInsert(command.Slot)) return null;

        if (source == destination && DuelZones.IsField(command.Zone))
        {
            var card = cards[0];
            if (command.Enabled != card.FaceDown || command.Defense != card.Defense) return null;
        }
        else if (command.Zone == ZoneType.FieldMonster && command.Enabled != command.Defense) return null;

        var count = cards.Length;
        var selection = count == 1 ? "a card" : $"{count} cards";
        return new(command, actor, controller, source, destination, cards,
            $"move {selection} from {controller.Name}'s {ZoneName(source.Type)} to {target.Name}'s {ZoneName(destination.Type)}",
            new(controller.Name) { Zone = source.Type, DestinationPlayer = target.Name, DestinationZone = destination.Type,
                Count = count == 1 ? null : count });
    }

    private static DuelPlan? PlanView(DuelSeat actor, DuelSeat target, DuelCommand command)
    {
        if (actor == target || !target.Zones.TryGetValue(command.Zone, out var zone)) return null;
        var cards = zone.Cards.OfType<DuelCard>().ToArray();
        if (command.Selection is { } selection)
        {
            var references = selection.ToHashSet();
            cards = cards.Where(c => references.Contains(c.ReferenceFor(false, zone.Type))).ToArray();
            if (cards.Length != selection.Length) return null;
        }
        else if (zone.Type is not (ZoneType.Deck or ZoneType.Hand or ZoneType.ExtraDeck)) return null;
        if (!cards.Any(c => !c.IsPublic(zone.Type))) return null;
        return new(command, actor, target, zone, null, cards, $"view {cards.Length} card(s) in {target.Name}'s {ZoneName(zone.Type)}",
            new(target.Name) { Zone = zone.Type, Count = cards.Length });
    }

    public static string ZoneName(ZoneType type) => type switch
    {
        ZoneType.FieldMonster => "monster field", ZoneType.FieldSpellTrap => "spell/trap field", ZoneType.FieldMagic => "field zone",
        ZoneType.Banished => "banished zone",
        ZoneType.ExtraDeck => "Extra Deck",
        _ => type.ToString().ToLowerInvariant()
    };
}

internal sealed class DuelPermission(Guid id, DuelPlan plan)
{
    public Guid Id { get; } = id;
    public DuelPlan Plan { get; } = plan;
    public PermissionStatus Status { get; set; }

    public PermissionView Project(DuelSeat viewer)
    {
        var visible = Status == PermissionStatus.Pending && Plan.Command.Action == DuelAction.Move &&
            Plan.Cards.Length > 1 && Plan.IsCurrent
            ? Plan.Cards.Select(card => viewer.Zones[Plan.Source.Type] == Plan.Source || card.IsPublic(Plan.Source.Type)
                ? card.Details : null).ToArray() : null;
        return new(Id, Plan.Actor.Number, Plan.Affected.Number, Plan.Command.Action, Plan.Summary, Status)
        {
            SummaryText = Plan.SummaryText,
            Placement = Plan.Command is { Action: DuelAction.Move, Zone: ZoneType.Deck or ZoneType.FieldMonster or ZoneType.FieldSpellTrap or ZoneType.FieldMagic } move
                ? new(move.Slot, move.Enabled, move.Defense, move.DeckPosition) : null,
            SelectedCardNames = visible?.Select(card => card?.Name).ToArray(),
            SelectedCardNamesPt = visible?.Any(card => card?.NamePt is not null) == true
                ? visible.Select(card => card?.NamePt).ToArray() : null
        };
    }
}
