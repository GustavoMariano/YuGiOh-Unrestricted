using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed class DuelCard(CardDetails details)
{
    public CardDetails Details { get; } = details;
    public Guid Reference { get; private set; } = Guid.NewGuid();
    public Guid HiddenReference { get; private set; } = Guid.NewGuid();
    public bool FaceDown { get; set; } = true;
    public bool Defense { get; set; }
    public bool Revealed { get; set; }

    public void RenewReferences()
    {
        Reference = Guid.NewGuid();
        HiddenReference = Guid.NewGuid();
    }

    public static DuelCard FromCatalog(Card card) => new(new CardDetails(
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
        var field = zone is ZoneType.FieldMonster or ZoneType.FieldMagic or ZoneType.FieldSpellTrap;
        return new(ReferenceFor(owner, zone), field ? FaceDown : !publiclyVisible, field && Defense,
            publiclyVisible, owner || publiclyVisible ? Details : null);
    }
}

internal sealed class DuelZone(ZoneType type, int slots = 0)
{
    public ZoneType Type { get; } = type;
    public List<DuelCard?> Cards { get; } = new(new DuelCard?[slots]);
    public long Revision { get; private set; }

    public bool CanInsert(int slot) => slots == 0 || (slot >= 0 && slot < slots && Cards[slot] is null);

    public void Remove(DuelCard card)
    {
        if (slots == 0) Cards.Remove(card);
        else Cards[Cards.IndexOf(card)] = null;
        Revision++;
    }

    public void Insert(DuelCard card, int slot = 0, DeckPosition position = DeckPosition.Bottom)
    {
        if (slots != 0) Cards[slot] = card;
        else if (Type == ZoneType.Deck && position != DeckPosition.Bottom)
            Cards.Insert(position == DeckPosition.Top ? 0 : Cards.Count / 2, card);
        else Cards.Add(card);
        Revision++;
    }

    public void Replace(IEnumerable<DuelCard> cards)
    {
        Cards.Clear();
        Cards.AddRange(cards);
        Revision++;
    }

    public void Shuffle()
    {
        var cards = Cards.ToArray();
        Random.Shared.Shuffle(cards);
        foreach (var card in cards.OfType<DuelCard>()) card.RenewReferences();
        Cards.Clear();
        Cards.AddRange(cards);
        Revision++;
    }

    public void Changed() => Revision++;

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
    public long NextSequence { get; set; } = 1;
    public int Life { get; set; } = 8000;
    public bool Ready { get; set; }
    public bool AllowOpponent { get; set; }
    public Dictionary<ZoneType, DuelZone> Zones { get; } = new()
    {
        [ZoneType.Hand] = new(ZoneType.Hand),
        [ZoneType.Deck] = new(ZoneType.Deck),
        [ZoneType.Graveyard] = new(ZoneType.Graveyard),
        [ZoneType.FieldMonster] = new(ZoneType.FieldMonster, 5),
        [ZoneType.FieldSpellTrap] = new(ZoneType.FieldSpellTrap, 5),
        [ZoneType.FieldMagic] = new(ZoneType.FieldMagic, 1)
    };

    public DuelPlayerView Project(bool owner) => new(Number, Name, Connection is not null, Life, Ready, AllowOpponent,
        Zones[ZoneType.Hand].ProjectCards(owner), Zones[ZoneType.Deck].ProjectCards(owner),
        Zones[ZoneType.Graveyard].ProjectCards(owner), Zones[ZoneType.FieldMonster].ProjectSlots(owner),
        Zones[ZoneType.FieldSpellTrap].ProjectSlots(owner), Zones[ZoneType.FieldMagic].ProjectSlots(owner)[0]);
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
