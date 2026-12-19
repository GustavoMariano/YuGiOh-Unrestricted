using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed record DuelPlan(DuelCommand Command, DuelSeat Actor, DuelSeat Affected, DuelZone Source,
    DuelZone? Destination, DuelCard[] Cards, string Summary)
{
    private readonly long _sourceRevision = Source.Revision;
    private readonly long? _destinationRevision = Destination?.Revision;
    private readonly Guid[] _references = Cards.Select(c => c.Reference).ToArray();

    public bool IsCurrent => _sourceRevision == Source.Revision && _destinationRevision == Destination?.Revision && CardsStillPresent;
    public bool CardsStillPresent => Cards.Select(c => c.Reference).SequenceEqual(_references) && Cards.All(Source.Cards.Contains);

    public bool SameAction(DuelPlan other) => Command.Action == other.Command.Action &&
        Source == other.Source && Destination == other.Destination && _references.ToHashSet().SetEquals(other._references) &&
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
                return deck.Cards.FirstOrDefault() is { } top
                    ? new(cmd, actor, target, deck, target.Zones[ZoneType.Hand], [top], $"draw one card from {target.Name}'s deck") : null;
            case DuelAction.Shuffle:
                return new(cmd, actor, target, deck, null, [], $"shuffle {target.Name}'s deck");
            case DuelAction.View:
                return PlanView(actor, target, cmd);
            case DuelAction.Move or DuelAction.Flip or DuelAction.Position or DuelAction.Reveal:
                foreach (var owner in seats)
                foreach (var zone in owner.Zones.Values)
                {
                    var card = zone.Cards.OfType<DuelCard>().FirstOrDefault(c => c.ReferenceFor(owner == actor, zone.Type) == cmd.Reference);
                    if (card is null) continue;
                    var affected = owner == actor && cmd.Action == DuelAction.Move ? target : owner;
                    if (cmd.Action != DuelAction.Move)
                    {
                        if (zone.Type == ZoneType.Deck || (cmd.Action == DuelAction.Position && !DuelZones.IsField(zone.Type)) ||
                            (cmd.Action == DuelAction.Reveal && zone.Type != ZoneType.Hand)) return null;
                        var operation = cmd.Action switch { DuelAction.Flip => "flip a card", DuelAction.Position => "change a card's position", _ => "change a card's visibility" };
                        return new(cmd, actor, affected, zone, null, [card], $"{operation} in {owner.Name}'s {ZoneName(zone.Type)}");
                    }
                    if (!target.Zones.TryGetValue(cmd.Zone, out var destination) || !destination.CanInsert(cmd.Slot)) return null;
                    return new(cmd, actor, affected, zone, destination, [card],
                        $"move a card from {owner.Name}'s {ZoneName(zone.Type)} to {target.Name}'s {ZoneName(destination.Type)}");
                }
                break;
        }
        return null;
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
        else if (zone.Type is not (ZoneType.Deck or ZoneType.Hand)) return null;
        if (!cards.Any(c => !c.IsPublic(zone.Type))) return null;
        return new(command, actor, target, zone, null, cards, $"view {cards.Length} card(s) in {target.Name}'s {ZoneName(zone.Type)}");
    }

    public static string ZoneName(ZoneType type) => type switch
    {
        ZoneType.FieldMonster => "monster field", ZoneType.FieldSpellTrap => "spell/trap field", ZoneType.FieldMagic => "field zone",
        _ => type.ToString().ToLowerInvariant()
    };
}

internal sealed class DuelPermission(Guid id, DuelPlan plan)
{
    public Guid Id { get; } = id;
    public DuelPlan Plan { get; } = plan;
    public PermissionStatus Status { get; set; }

    public PermissionView Project() => new(Id, Plan.Actor.Number, Plan.Affected.Number, Plan.Command.Action, Plan.Summary, Status);
}
