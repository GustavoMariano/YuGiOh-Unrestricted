using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal readonly record struct DuelReferences(Guid Visible, Guid Hidden)
{
    public static DuelReferences Create() => new(Guid.NewGuid(), Guid.NewGuid());
}

internal sealed class DuelCard(Guid catalogId, int originSeat, CardDetails details)
{
    public Guid InstanceId { get; } = Guid.NewGuid();
    public Guid CatalogId { get; } = catalogId;
    public int OriginSeat { get; } = originSeat;
    public CardDetails Details { get; } = details;
    private DuelReferences _references = DuelReferences.Create();
    public Guid Reference => _references.Visible;
    public Guid HiddenReference => _references.Hidden;
    public bool FaceDown { get; private set; } = true;
    public bool Defense { get; private set; }
    public bool Revealed { get; private set; }

    public void SetState(bool faceDown, bool defense, bool revealed, DuelReferences references)
    {
        FaceDown = faceDown;
        Defense = defense;
        Revealed = revealed;
        _references = references;
    }

    public void SetReferences(DuelReferences references) => _references = references;

    public static DuelCard FromCatalog(Card card, int originSeat) => new(card.Id, originSeat, new CardDetails(
        card.Name, card.Description, card.ImageUrl, card.Attack, card.Defense, card.Level));

    public bool IsPublic(ZoneType zone) => zone switch
    {
        ZoneType.Deck => false,
        ZoneType.Hand => Revealed,
        _ => !FaceDown && Revealed
    };

    public Guid ReferenceFor(bool owner, ZoneType zone) => owner || IsPublic(zone) ? Reference : HiddenReference;

    public DuelCardView Project(bool owner, ZoneType zone)
    {
        var publiclyVisible = IsPublic(zone);
        var field = DuelZones.IsField(zone);
        return new(ReferenceFor(owner, zone), field ? FaceDown : !publiclyVisible, field && Defense,
            publiclyVisible, owner || publiclyVisible ? Details : null);
    }
}

internal sealed class DuelZone(ZoneType type)
{
    public ZoneType Type { get; } = type;
    private List<DuelCard?> _cards = new(new DuelCard?[DuelZones.Slots(type)]);
    public IReadOnlyList<DuelCard?> Cards => _cards;
    public long Revision { get; private set; }

    public bool CanInsert(int slot) => DuelZones.IsField(Type)
        ? slot >= 0 && slot < _cards.Count && _cards[slot] is null
        : slot == 0;

    public bool TryMoveTo(DuelCard card, DuelZone destination, int slot, DeckPosition position, bool faceDown, bool defense)
    {
        var origin = _cards.IndexOf(card);
        var sameZone = this == destination;
        if (origin < 0 || !destination.CanInsert(slot) || !Enum.IsDefined(position) ||
            (!sameZone && destination._cards.Contains(card))) return false;

        var field = DuelZones.IsField(destination.Type);
        var sizeAfterRemoval = destination._cards.Count - (sameZone && !field ? 1 : 0);
        var insertion = destination.Type == ZoneType.Deck ? position switch
        {
            DeckPosition.Top => 0,
            DeckPosition.Middle => sizeAfterRemoval / 2,
            _ => sizeAfterRemoval
        } : sizeAfterRemoval;
        var references = DuelReferences.Create();
        if (!field && !sameZone) destination._cards.EnsureCapacity(sizeAfterRemoval + 1);

        if (DuelZones.IsField(Type)) _cards[origin] = null;
        else _cards.RemoveAt(origin);
        if (field) destination._cards[slot] = card;
        else destination._cards.Insert(insertion, card);
        if (sameZone && !field) card.SetReferences(references);
        else card.SetState(destination.Type == ZoneType.Deck || (field && faceDown), field && defense,
            destination.Type == ZoneType.Graveyard || (field && !faceDown), references);
        Revision++;
        if (!sameZone) destination.Revision++;
        return true;
    }

    public void LoadDeck(List<DuelCard?> cards)
    {
        _cards = cards;
        Revision++;
    }

    public ShufflePlan PrepareShuffle(Random random)
    {
        var cards = _cards.ToArray();
        random.Shuffle(cards);
        return new ShufflePlan(this, [.. cards], cards.Select(_ => DuelReferences.Create()).ToArray());
    }

    internal sealed class ShufflePlan(DuelZone zone, List<DuelCard?> order, DuelReferences[] references)
    {
        public void Apply()
        {
            for (var i = 0; i < order.Count; i++) order[i]!.SetReferences(references[i]);
            zone._cards = order;
            zone.Revision++;
        }
    }

    public void SetCardState(DuelCard card, bool faceDown, bool defense, bool revealed)
    {
        card.SetState(faceDown, defense, revealed, DuelReferences.Create());
        Revision++;
    }

    public DuelCardView[] ProjectCards(bool owner)
    {
        var cards = Cards.OfType<DuelCard>().Select(c => c.Project(owner, Type));
        // Opponent hand/deck selectors must never encode the underlying order.
        return (!owner && (Type is ZoneType.Deck or ZoneType.Hand) ? cards.OrderBy(c => c.Reference) : cards).ToArray();
    }

    public DuelCardView?[] ProjectSlots(bool owner) => Cards.Select(c => c?.Project(owner, Type)).ToArray();
}

internal sealed class DuelSeat(int number, Guid userId, string name)
{
    public int Number { get; } = number;
    public Guid UserId { get; } = userId;
    public string Name { get; set; } = name;
    public HubCallerContext? Connection { get; set; }
    public long Generation { get; set; }
    public DateTimeOffset? ReconnectUntil { get; set; }
    public long NextSequence { get; set; } = 1;
    public DuelReceipt? LastCommand { get; set; }
    public int Life { get; set; } = 8000;
    public Guid? SelectedDeckId { get; set; }
    public bool Ready { get; set; }
    public bool AllowOpponent { get; set; }
    public Dictionary<ZoneType, DuelZone> Zones { get; } = new()
    {
        [ZoneType.Hand] = new(ZoneType.Hand),
        [ZoneType.Deck] = new(ZoneType.Deck),
        [ZoneType.Graveyard] = new(ZoneType.Graveyard),
        [ZoneType.FieldMonster] = new(ZoneType.FieldMonster),
        [ZoneType.FieldSpellTrap] = new(ZoneType.FieldSpellTrap),
        [ZoneType.FieldMagic] = new(ZoneType.FieldMagic)
    };

    public DuelPlayerView Project(bool owner) => new(Number, Name, Connection is not null, Life, Ready, AllowOpponent,
        Zones[ZoneType.Hand].ProjectCards(owner), Zones[ZoneType.Deck].ProjectCards(owner),
        Zones[ZoneType.Graveyard].ProjectCards(owner), Zones[ZoneType.FieldMonster].ProjectSlots(owner),
        Zones[ZoneType.FieldSpellTrap].ProjectSlots(owner), Zones[ZoneType.FieldMagic].ProjectSlots(owner)[0],
        Connection is not null ? DuelPresence.Connected : ReconnectUntil is not null ? DuelPresence.Reconnecting : DuelPresence.Disconnected);
}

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
}

internal sealed class DuelPermission(Guid id, DuelPlan plan)
{
    public Guid Id { get; } = id;
    public DuelPlan Plan { get; } = plan;
    public PermissionStatus Status { get; set; }

    public PermissionView Project() => new(Id, Plan.Actor.Number, Plan.Affected.Number, Plan.Command.Action, Plan.Summary, Status);
}
