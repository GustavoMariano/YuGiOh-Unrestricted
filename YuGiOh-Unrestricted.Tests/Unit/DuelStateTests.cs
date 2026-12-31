using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Tests.Unit;

public class DuelStateTests
{
    [Fact]
    public void ChatKeepsTheLatestHundredMessagesWithoutChangingThePublicLog()
    {
        var room = new TestDuel();
        room.Start([1]);
        var baseline = room.State.Project(room.A);
        for (var i = 1; i <= 105; i++)
            Assert.True(room.State.SendChat(room.A, $"Message {i}"));
        var updated = room.State.ProjectUpdate(room.B);
        Assert.Equal(Enumerable.Range(6, 100).Select(number => (long)number), updated.Chat.Select(message => message.Number));
        Assert.Equal(baseline.Log, updated.Log);
    }

    [Fact]
    public void AttackMarkersExpireIndependentlyWhileTheLogRemains()
    {
        var clock = new AttackClock();
        var room = new TestDuel(clock: clock);
        room.Start([2]);
        var state = room.State.Project(room.A);
        var actor = state.TurnSeat == room.A.Number ? room.A : room.B;
        Assert.Equal(DuelStatus.Applied, room.Act(actor, new(DuelAction.Draw)).Status);
        var card = Assert.Single(room.State.Project(actor).Self.Hand);
        Assert.Equal(DuelStatus.Applied, room.Act(actor,
            new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldMonster)).Status);
        var attacker = room.State.Project(actor).Self.Monsters[0]!;
        var command = new DuelCommand(DuelAction.Attack, Reference: attacker.Reference, TurnNumber: state.TurnNumber);
        Assert.Equal(DuelStatus.Applied, room.Act(actor, command).Status);
        clock.Advance(4);
        Assert.Equal(DuelStatus.Applied, room.Act(actor, command).Status);
        Assert.Equal(2, room.State.Project(room.B).Attacks.Length);
        clock.Advance(1);
        Assert.Single(room.State.ProjectUpdate(room.B).Attacks);
        clock.Advance(4);
        var expired = room.State.Project(room.A);
        Assert.Empty(expired.Attacks);
        Assert.Equal(2, expired.Log.Count(entry => entry.Text?.Id == DuelLogTextId.AttackDeclared));
    }

    [Fact]
    public void TheHistoryRecoveryRangeHasAFixedLimitAndPreservesAllEvents()
    {
        var room = new TestDuel();
        room.Start([2]);
        for (var i = 0; i < 600; i++) room.Act(room.A, new(DuelAction.Coin));
        var update = room.State.ProjectUpdate(room.B);
        var first = room.State.LogAfter(room.B, 0);
        var second = room.State.LogAfter(room.B, 256);
        var last = room.State.LogAfter(room.B, 512);
        Assert.Equal(602, update.LogThrough);
        Assert.Equal(24, update.Log.Length);
        Assert.Equal(256, first.Entries.Length);
        Assert.Equal(256, second.Entries.Length);
        Assert.Equal(90, last.Entries.Length);
        Assert.Equal(room.State.Project(room.B).Log, first.Entries.Concat(second.Entries).Concat(last.Entries));
    }

    [Fact]
    public void PreparationExpandsDistinctCopiesAndFailuresKeepThePreparedDeck()
    {
        var room = new TestDuel();
        var a = room.A;
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Draw)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Ready)).Status);
        var deck = MakeDeck(a, 3, 1);
        Assert.Equal(DuelStatus.Applied, room.Select(a, deck).Status);
        var initial = room.Deck(a).ToArray();
        Assert.Equal(4, initial.Length);
        Assert.Equal(3, initial.Count(card => card.CatalogId == deck.Cards.First().CardId));
        Assert.Equal(4, initial.Select(card => card.InstanceId).Distinct().Count());
        Assert.All(initial, card => Assert.Equal(a.Number, card.OriginSeat));

        var ready = new DuelCommand(DuelAction.Ready, Sequence: a.NextSequence);
        Assert.Equal(DuelStatus.Applied, room.State.Execute(a, ready).Status);
        Assert.Equal(DuelStatus.OutOfSequence, room.State.Execute(a, ready).Status);
        var orphan = MakeDeck(a, 1);
        orphan.Cards.Single().Card = null!;
        var oversized = MakeDeck(a, Enumerable.Repeat(3, 17).ToArray());
        var duplicate = MakeDeck(a, 1, 1);
        duplicate.Cards.Last().Card = duplicate.Cards.First().Card;
        duplicate.Cards.Last().CardId = duplicate.Cards.First().CardId;
        foreach (var invalid in new[] { MakeDeck(a), MakeDeck(a, 0), MakeDeck(a, 4),
                     MakeDeck(a, int.MaxValue, int.MaxValue), oversized, orphan, duplicate, MakeDeck(room.B, 1) })
        {
            Assert.Equal(DuelStatus.Rejected, room.Select(a, invalid).Status);
            Assert.Equal(initial, room.Deck(a));
            Assert.True(a.Ready);
            Assert.Equal(deck.Id, a.SelectedDeckId);
        }

        Assert.Equal(DuelStatus.Applied, room.Select(room.B, MakeDeck(room.B, 2)).Status);
        var conserved = DuelInvariants.Instances(room.State);
        var beforeStartReferences = DuelInvariants.Positions(room.State).Select(position => position.Visible).ToHashSet();
        Assert.Equal(DuelStatus.Applied, room.Act(room.B, new(DuelAction.Ready)).Status);
        Assert.True(room.State.Project(a).Started);
        Assert.DoesNotContain(DuelInvariants.Positions(room.State), position => beforeStartReferences.Contains(position.Visible));
        var startedPositions = DuelInvariants.Positions(room.State);
        var revision = room.State.Revision;
        Assert.Equal(revision, room.State.Project(a).Revision);
        Assert.Equal(revision, room.State.Project(room.B).Revision);
        Assert.Equal(DuelStatus.Rejected, room.Select(a, MakeDeck(a, 1)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Ready)).Status);
        Assert.Equal(DuelStatus.OutOfSequence, room.State.Execute(a, ready).Status);
        Assert.Equal(startedPositions, DuelInvariants.Positions(room.State));
        Assert.Single(room.State.Project(a).Log, entry => entry.Message.Contains("duel started", StringComparison.Ordinal));
        DuelInvariants.Check(room.State, conserved);
    }

    [Theory]
    [InlineData(DeckPosition.Top, 0)]
    [InlineData(DeckPosition.Middle, 2)]
    [InlineData(DeckPosition.Bottom, 4)]
    public void MovingWithinTheDeckUsesThePositionAfterRemoval(DeckPosition position, int to)
    {
        var room = new TestDuel();
        room.Start([3, 2]);
        var initial = room.Deck(room.A).ToArray();
        var card = initial[1];
        var oldReference = card.Reference;
        var expected = initial.Where(item => item != card).ToList();
        expected.Insert(to, card);
        var identities = DuelInvariants.Instances(room.State);
        Assert.Equal(DuelStatus.Applied, room.Act(room.A,
            new(DuelAction.Move, Reference: oldReference, Zone: ZoneType.Deck, DeckPosition: position)).Status);
        Assert.Equal(expected, room.Deck(room.A));
        Assert.NotEqual(oldReference, card.Reference);
        Assert.Equal(DuelStatus.Rejected, room.Act(room.A, new(DuelAction.Move, Reference: oldReference, Zone: ZoneType.Hand)).Status);
        DuelInvariants.Check(room.State, identities);
    }

    [Fact]
    public void DrawAndShuffleHandleEmptyAndSingletonDecksWithoutBreakingPrivacy()
    {
        var room = new TestDuel();
        room.Start([1]);
        var identities = DuelInvariants.Instances(room.State);
        var card = Assert.Single(room.Deck(room.A));
        var oldHidden = Assert.Single(room.State.Project(room.B).Opponent!.Deck).Reference;
        Assert.Equal(DuelStatus.Applied, room.Act(room.A, new(DuelAction.Shuffle)).Status);
        var hidden = Assert.Single(room.State.Project(room.B).Opponent!.Deck);
        Assert.NotEqual(oldHidden, hidden.Reference);
        Assert.Null(hidden.Details);
        foreach (var quantity in new[] { -1, 0, 2, int.MaxValue })
            Assert.Equal(DuelStatus.Rejected, room.Act(room.A, new(DuelAction.Draw, Quantity: quantity)).Status);
        Assert.Same(card, Assert.Single(room.Deck(room.A)));

        var draw = new DuelCommand(DuelAction.Draw, Sequence: room.A.NextSequence);
        Assert.Equal(DuelStatus.Applied, room.State.Execute(room.A, draw).Status);
        Assert.Equal(DuelStatus.OutOfSequence, room.State.Execute(room.A, draw).Status);
        Assert.Equal("That deck is empty.", room.Act(room.A, new(DuelAction.Draw)).Message);
        Assert.Equal(DuelStatus.Applied, room.Act(room.A, new(DuelAction.Shuffle)).Status);
        Assert.Same(card, Assert.Single(room.A.Zones[ZoneType.Hand].Cards));
        Assert.Single(room.State.Project(room.B).Log, entry => entry.Message.Contains("draw one card", StringComparison.Ordinal));
        DuelInvariants.Check(room.State, identities);
    }

    [Fact]
    public void MovingInsideTheSameListKeepsItsExistingVisibility()
    {
        var room = new TestDuel();
        room.Start([2]);
        var identities = DuelInvariants.Instances(room.State);
        var a = room.A;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Draw)).Status);
        var card = Assert.IsType<DuelCard>(Assert.Single(a.Zones[ZoneType.Hand].Cards));
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Reveal, Reference: card.Reference, Enabled: true)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Hand)).Status);
        Assert.Equal(card.Details, Assert.Single(room.State.Project(room.B).Opponent!.Hand).Details);

        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Graveyard)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Flip, Reference: card.Reference, Enabled: true)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Graveyard)).Status);
        Assert.Equal(card.Details, Assert.Single(room.State.Project(room.B).Opponent!.Graveyard).Details);
        DuelInvariants.Check(room.State, identities);
    }

    [Fact]
    public void TransfersKeepOriginAndCloseViewsAndObsoleteApprovals()
    {
        var room = new TestDuel();
        room.Start([2]);
        var identities = DuelInvariants.Instances(room.State);
        var a = room.A;
        var b = room.B;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Draw)).Status);
        var card = Assert.IsType<DuelCard>(Assert.Single(a.Zones[ZoneType.Hand].Cards));
        var projected = Assert.Single(room.State.Project(b).Opponent!.Hand);
        Assert.Equal(DuelStatus.Pending, room.Act(b, new(DuelAction.View, Target: a.Number, Selection: [projected.Reference])).Status);
        var viewRequest = Assert.Single(room.State.Project(a).Requests).Id;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Approve, Reference: viewRequest)).Status);
        Assert.Null(Assert.Single(room.State.Project(a).Views).Cards);
        Assert.Equal(card.Details, Assert.Single(Assert.Single(room.State.Project(b).Views).Cards!));

        var move = new DuelCommand(DuelAction.Move, Reference: projected.Reference, Zone: ZoneType.Hand);
        Assert.Equal(DuelStatus.Pending, room.Act(b, move).Status);
        var obsolete = Assert.Single(room.State.Project(a).Requests, item => item.Status == PermissionStatus.Pending).Id;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldSpellTrap, Slot: 4, Enabled: true)).Status);
        Assert.Empty(room.State.Project(b).Views);
        Assert.Equal(PermissionStatus.Stale, room.State.Project(a).Requests.Single(item => item.Id == obsolete).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Approve, Reference: obsolete)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(b, move).Status);

        var field = room.State.Project(b).Opponent!.Spells[4]!;
        Assert.Null(field.Details);
        Assert.Equal(DuelStatus.Pending, room.Act(b, move with { Reference = field.Reference }).Status);
        var take = Assert.Single(room.State.Project(a).Requests, item => item.Status == PermissionStatus.Pending).Id;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Approve, Reference: take)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Approve, Reference: take)).Status);
        Assert.Same(card, Assert.Single(b.Zones[ZoneType.Hand].Cards));
        Assert.Null(room.State.Project(a).Opponent!.Hand.Single().Details);
        Assert.Equal(card.Details, room.State.Project(b).Self.Hand.Single().Details);
        Assert.Equal(a.Number, card.OriginSeat);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Graveyard)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldMagic)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldMonster, Slot: 4)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Hand)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldMonster, Slot: 4)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Deck, DeckPosition: DeckPosition.Bottom)).Status);
        DuelInvariants.Check(room.State, identities);
    }

    [Fact]
    public void InvalidSlotsReferencesAndZoneStatesLeaveTheBoardUntouched()
    {
        var room = new TestDuel();
        var other = new TestDuel();
        room.Start([3]);
        other.Start([1]);
        var a = room.A;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Draw)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Draw)).Status);
        var cards = a.Zones[ZoneType.Hand].Cards.ToArray();
        var field = new DuelCommand(DuelAction.Move, Reference: cards[0]!.Reference, Zone: ZoneType.FieldMonster, Slot: 1, Enabled: true, Defense: true);
        Assert.Equal(DuelStatus.Applied, room.Act(a, field).Status);
        var occupied = field with { Reference = cards[1]!.Reference };
        var before = DuelInvariants.Positions(room.State);
        var log = room.State.Project(a).Log;
        foreach (var invalid in new[] { occupied, occupied with { Slot = -1 }, occupied with { Slot = 5 },
                     occupied with { Slot = int.MaxValue }, occupied with { Reference = other.Deck(other.A).Single().Reference },
                     field, new(DuelAction.Move, Reference: occupied.Reference, Zone: ZoneType.Hand, Slot: 1),
                     occupied with { Zone = (ZoneType)91 }, occupied with { DeckPosition = (DeckPosition)(-10) },
                     new(DuelAction.Position, Reference: occupied.Reference, Enabled: true),
                     new(DuelAction.Flip, Reference: room.Deck(a).Single().Reference, Enabled: false),
                     new((DuelAction)123), new(DuelAction.Coin, Enabled: true) })
        {
            Assert.Equal(DuelStatus.Rejected, room.Act(a, invalid).Status);
            Assert.Equal(before, DuelInvariants.Positions(room.State));
            Assert.Equal(log, room.State.Project(a).Log);
        }
        Assert.True(room.State.Project(room.B).Opponent!.Monsters[1]!.Defense);
        Assert.Null(room.State.Project(room.B).Opponent!.Monsters[1]!.Details);
        var moved = cards[0]!;
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Position, Reference: moved.Reference)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Flip, Reference: moved.Reference)).Status);
        Assert.False(room.State.Project(room.B).Opponent!.Monsters[1]!.Defense);
        Assert.Equal(moved.Details, room.State.Project(room.B).Opponent!.Monsters[1]!.Details);
    }

    [Fact]
    public void FieldMagicUsesOnePublicSlotPerSeatAndOnlyFixedExitDestinations()
    {
        var room = new TestDuel();
        room.Start([3]);
        var a = room.A;
        var b = room.B;
        var field = new DuelCommand(DuelAction.Move, Zone: ZoneType.FieldMagic, Reference: room.Deck(a).First().Reference);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, field with { Enabled = true }).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, field with { Defense = true }).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, field with { Zone = ZoneType.Banished }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, field).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(b, field with { Reference = room.Deck(b).First().Reference }).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, field with { Reference = room.Deck(a).First().Reference }).Status);
        var board = room.State.Project(a);
        Assert.False(board.Self.Field!.FaceDown);
        Assert.False(board.Opponent!.Field!.FaceDown);
        foreach (var command in new[]
        {
            new DuelCommand(DuelAction.Flip, Enabled: true),
            new DuelCommand(DuelAction.Position, Enabled: true),
            new DuelCommand(DuelAction.Reveal, Enabled: true),
            new DuelCommand(DuelAction.Move, Zone: ZoneType.FieldMonster),
            new DuelCommand(DuelAction.Move, Zone: ZoneType.FieldSpellTrap),
            new DuelCommand(DuelAction.Move, Zone: ZoneType.Banished),
            new DuelCommand(DuelAction.Move, Zone: ZoneType.Deck, DeckPosition: DeckPosition.Bottom)
        })
            Assert.Equal(DuelStatus.Rejected, room.Act(a, command with { Reference = board.Self.Field.Reference }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: board.Self.Field.Reference, Zone: ZoneType.Deck)).Status);
        var card = room.Deck(a).First();
        Assert.Equal(board.Self.Field.Details, card.Details);
        Assert.Equal(DuelStatus.Applied, room.Act(a, field with { Reference = card.Reference }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Hand)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, field with { Reference = card.Reference }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Graveyard)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Deck, DeckPosition: DeckPosition.Middle)).Status);
    }

    [Theory]
    [InlineData(ZoneType.FieldMonster, false, false)]
    [InlineData(ZoneType.FieldMonster, true, true)]
    [InlineData(ZoneType.FieldSpellTrap, false, false)]
    [InlineData(ZoneType.FieldSpellTrap, true, false)]
    public void InitialPlacementAndReorganizationFollowTheSlotCategory(ZoneType zone, bool faceDown, bool defense)
    {
        var room = new TestDuel();
        room.Start([3], YuGiOh_Unrestricted.Core.Models.Enums.ECardType.Spell);
        var a = room.A;
        var card = room.Deck(a).First();
        var move = new DuelCommand(DuelAction.Move, Reference: card.Reference, Zone: zone, Enabled: faceDown, Defense: defense);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, move with { Defense = !defense }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, move).Status);
        Assert.Equal(faceDown, card.FaceDown);
        Assert.Equal(defense, card.Defense);
        var reorganization = move with { Reference = card.Reference, Slot = 1 };
        Assert.Equal(DuelStatus.Rejected, room.Act(a, reorganization with { Enabled = !faceDown }).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, reorganization).Status);
        Assert.Same(card, a.Zones[zone].Cards[1]);
        Assert.Equal(faceDown, card.FaceDown);
        Assert.Equal(defense, card.Defense);
    }

    [Fact]
    public void RecoveringAnOpponentCardKeepsExecutorAndUsesItsCurrentControllerForBurial()
    {
        var room = new TestDuel();
        room.Start([2]);
        var original = DuelInvariants.Instances(room.State);
        var a = room.A;
        var b = room.B;
        var card = room.Deck(a).First();
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Graveyard)).Status);
        var take = new DuelCommand(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.FieldMonster, Enabled: true, Defense: true);
        Assert.Equal(DuelStatus.Rejected, room.Act(b, take with { Target = a.Number }).Status);
        Assert.Equal(DuelStatus.Pending, room.Act(b, take).Status);
        var pending = Assert.Single(room.State.Project(a).Requests);
        Assert.Equal(b.Number, pending.RequestedBy);
        Assert.True(pending.Placement?.Defense);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Approve, Reference: pending.Id)).Status);
        Assert.Same(card, b.Zones[ZoneType.FieldMonster].Cards[0]);
        Assert.Equal(a.Number, card.OriginSeat);
        Assert.Equal(DuelStatus.Pending, room.Act(a, new(DuelAction.Move, Reference: card.HiddenReference, Zone: ZoneType.Graveyard)).Status);
        pending = Assert.Single(room.State.Project(b).Requests, item => item.Status == PermissionStatus.Pending);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Approve, Reference: pending.Id)).Status);
        Assert.Same(card, Assert.Single(b.Zones[ZoneType.Graveyard].Cards));
        Assert.Equal(DuelStatus.Pending, room.Act(a, new(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Deck)).Status);
        pending = Assert.Single(room.State.Project(b).Requests, item => item.Status == PermissionStatus.Pending);
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.Approve, Reference: pending.Id)).Status);
        Assert.Same(card, room.Deck(a).First());
        DuelInvariants.Check(room.State, original);
    }

    [Fact]
    public void LifeAndRollsUseOneResultPerSequenceAndEndingKeepsTheHistory()
    {
        var room = new TestDuel();
        room.Start([1]);
        var a = room.A;
        var b = room.B;
        Assert.Equal(DuelStatus.Applied, room.Act(b, new(DuelAction.SetPermission, Enabled: true)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.Life, Target: b.Number, Delta: 1)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Life, Delta: int.MaxValue)).Status);
        var life = new DuelCommand(DuelAction.Life, Sequence: a.NextSequence, Delta: int.MinValue);
        Assert.Equal(DuelStatus.Applied, room.State.Execute(a, life).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(a, new(DuelAction.Life, Delta: -8001)).Status);
        Assert.Equal(DuelStatus.OutOfSequence, room.State.Execute(a, life).Status);
        Assert.Equal(int.MinValue + 8000, room.State.Project(b).Opponent!.Life);
        Assert.Equal(8001, room.State.Project(b).Self.Life);

        foreach (var action in new[] { DuelAction.Coin, DuelAction.Dice })
        {
            var roll = new DuelCommand(action, Sequence: a.NextSequence);
            Assert.Equal(DuelStatus.Applied, room.State.Execute(a, roll).Status);
            var first = room.State.Project(a);
            var second = room.State.Project(b);
            Assert.Equal(first.Coin, second.Coin);
            Assert.Equal(first.Dice, second.Dice);
            Assert.Contains(first.Coin, new[] { "Heads", "Tails" });
            if (action == DuelAction.Dice) Assert.InRange(first.Dice!.Value, 1, 6);
            Assert.Equal(action == DuelAction.Coin ? $"Coin: {first.Coin}." : $"Dice: {first.Dice}.", first.Log[^1].Message);
            Assert.Equal(DuelStatus.OutOfSequence, room.State.Execute(a, roll).Status);
            Assert.Equal(first.Log, room.State.Project(b).Log);
        }
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.View, Target: b.Number, Zone: ZoneType.Deck)).Status);
        Assert.Equal(DuelStatus.Pending, room.Act(b, new(DuelAction.View, Target: a.Number, Zone: ZoneType.Deck)).Status);
        Assert.Equal(DuelStatus.Applied, room.Act(a, new(DuelAction.EndDuel)).Status);
        var closed = room.State.Project(a);
        Assert.True(closed.Finished);
        Assert.Empty(closed.Views);
        Assert.DoesNotContain(closed.Requests, request => request.Status == PermissionStatus.Pending);
        Assert.False(closed.Opponent!.AllowOpponent);
        Assert.Equal(DuelStatus.Rejected, room.Act(b, new(DuelAction.EndDuel)).Status);
        Assert.Equal(DuelStatus.Rejected, room.Act(b, new(DuelAction.Shuffle)).Status);
        Assert.Equal(closed.Log, room.State.Project(b).Log);
    }

    [Theory]
    [InlineData(5129)]
    [InlineData(27017)]
    [InlineData(20261218)]
    public void SeededCommandsPreserveTheBoardAndPublicHistory(int seed)
    {
        var random = new Random(seed);
        var room = new TestDuel(seed);
        room.Start([3, 2, 2, 3]);
        var identities = DuelInvariants.Instances(room.State);
        var accepted = new HashSet<DuelAction>();
        var rejected = 0;
        var visitedBanished = false;
        var first = room.Deck(room.A).First();
        PermissionView? answer = null;
        for (var step = 0; step < 360; step++)
        {
            var actor = answer is not null ? room.State.Seats.Single(seat => seat.Number == answer.Affected)
                : step < 2 || random.Next(2) == 0 ? room.A : room.B;
            var opponent = actor == room.A ? room.B : room.A;
            var command = step switch
            {
                0 => new DuelCommand(DuelAction.Move, Reference: first.Reference, Zone: ZoneType.Graveyard),
                1 => new DuelCommand(DuelAction.Move, Reference: first.Reference, Zone: ZoneType.Banished),
                _ => answer is not null ? new(DuelAction.Approve, Reference: answer.Id) : Generate(room, actor, opponent, random)
            };
            answer = null;
            var before = DuelInvariants.Positions(room.State);
            var history = room.State.Project(actor).Log;
            try
            {
                var result = room.Act(actor, command);
                if (result.Status == DuelStatus.Pending && !accepted.Contains(DuelAction.Approve))
                    answer = room.State.Project(actor).Requests.Last(item => item.Status == PermissionStatus.Pending && item.RequestedBy == actor.Number);
                if (result.Status is DuelStatus.Rejected or DuelStatus.Pending)
                    Assert.Equal(before, DuelInvariants.Positions(room.State));
                if (result.Status == DuelStatus.Rejected)
                {
                    rejected++;
                    Assert.DoesNotContain(room.State.Project(actor).Log.Skip(history.Length), item =>
                        item.Message.StartsWith("Completed", StringComparison.Ordinal));
                }
                if (result.Status == DuelStatus.Applied) accepted.Add(command.Action);
                visitedBanished |= room.State.Seats.Any(seat => seat.Zones[ZoneType.Banished].Cards.Count != 0);
                Assert.Equal(history, room.State.Project(actor).Log.Take(history.Length));
                DuelInvariants.Check(room.State, identities);
            }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Seed {seed}, step {step}, action {command.Action}, zone {command.Zone}.", error);
            }
        }
        Assert.True(rejected > 30);
        Assert.Contains(DuelAction.Draw, accepted);
        Assert.Contains(DuelAction.Move, accepted);
        Assert.Contains(DuelAction.Shuffle, accepted);
        Assert.Contains(DuelAction.Approve, accepted);
        Assert.True(visitedBanished);
    }

    private static DuelCommand Generate(TestDuel room, DuelSeat actor, DuelSeat opponent, Random random)
    {
        var target = random.Next(2) == 0 ? actor : opponent;
        var sources = from holder in room.State.Seats
                      from zone in holder.Zones.Values
                      from card in zone.Cards.OfType<DuelCard>()
                      select (holder, zone, card);
        var items = sources.ToArray();
        var (owner, source, selected) = items[random.Next(items.Length)];
        var reference = selected.ReferenceFor(owner == actor, source.Type);
        var destination = (ZoneType)random.Next((int)ZoneType.Banished + 1);
        if (source.Type == ZoneType.Graveyard && random.Next(2) == 0) destination = ZoneType.Banished;
        var field = DuelZones.IsField(destination);
        var preserve = field && destination == source.Type && owner == actor;
        var down = preserve ? selected.FaceDown : destination != ZoneType.FieldMagic && field && random.Next(2) == 1;
        var defense = destination == ZoneType.FieldMonster && (preserve ? selected.Defense : down);
        var moveSeat = random.Next(5) == 0 ? target.Number : DuelZones.MoveSeat(actor.Number, owner.Number, destination);
        var pending = room.State.Project(actor).Requests.FirstOrDefault(request => request.Status == PermissionStatus.Pending);
        return random.Next(12) switch
        {
            0 => new(DuelAction.Draw, Target: target.Number, Quantity: random.Next(5) == 0 ? -1 : 1),
            1 => new(DuelAction.Shuffle, Target: target.Number),
            2 or 3 or 4 or 5 => new(DuelAction.Move, Target: moveSeat, Reference: reference, Zone: destination,
                Slot: field ? random.Next(-1, DuelZones.Slots(destination) + 1) : 0,
                DeckPosition: destination == ZoneType.Deck && !DuelZones.TopOnly(source.Type) ? (DeckPosition)random.Next(3) : DeckPosition.Top,
                Enabled: down, Defense: defense),
            6 => new(DuelAction.Flip, Reference: reference, Enabled: random.Next(2) == 1),
            7 => new(DuelAction.Position, Reference: reference, Enabled: random.Next(2) == 1),
            8 => new(DuelAction.View, Target: opponent.Number, Zone: random.Next(2) == 0 ? ZoneType.Hand : ZoneType.Deck),
            9 when pending is not null => new(pending.Affected == actor.Number ? DuelAction.Approve : DuelAction.Cancel, Reference: pending.Id),
            10 => new(DuelAction.SetPermission, Enabled: random.Next(2) == 1),
            _ => new(DuelAction.Move, Reference: Guid.Empty)
        };
    }

    private static Deck MakeDeck(DuelSeat owner, params int[] counts) =>
        MakeDeck(owner, counts, YuGiOh_Unrestricted.Core.Models.Enums.ECardType.Monster);

    private static Deck MakeDeck(DuelSeat owner, int[] counts, YuGiOh_Unrestricted.Core.Models.Enums.ECardType type)
    {
        var deck = new Deck { UserId = owner.UserId };
        for (var i = 0; i < counts.Length; i++)
        {
            var card = new Card { Name = $"Synthetic {owner.Number}/{i}", Type = type };
            deck.Cards.Add(new DeckCard { DeckId = deck.Id, Card = card, CardId = card.Id, Count = counts[i] });
        }
        return deck;
    }

    private sealed class AttackClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(int seconds) => now = now.AddSeconds(seconds);
    }

    private sealed class TestDuel
    {
        public TestDuel(int seed = 1029, TimeProvider? clock = null)
        {
            State = new DuelState("FA4401", clock ?? TimeProvider.System, new Random(seed));
            Assert.True(State.UpdateRoster(new MatchRoster(Guid.NewGuid(), "FA4401",
                [new(Guid.NewGuid(), "First", 1), new(Guid.NewGuid(), "Second", 2)])));
            A = State.Seats.Single(s => s.Number == 1);
            B = State.Seats.Single(s => s.Number == 2);
            A.Connection = new OnlineConnection("one");
            B.Connection = new OnlineConnection("two");
        }

        public DuelState State { get; }
        public DuelSeat A { get; }
        public DuelSeat B { get; }
        public IEnumerable<DuelCard> Deck(DuelSeat seat) => seat.Zones[ZoneType.Deck].Cards.OfType<DuelCard>();
        public DuelResult Act(DuelSeat seat, DuelCommand command) => State.Execute(seat, command with { Sequence = seat.NextSequence });
        public DuelResult Select(DuelSeat seat, Deck deck) => State.Execute(seat, new(DuelAction.SelectDeck, seat.NextSequence, Reference: deck.Id), deck);

        public void Start(int[] counts, YuGiOh_Unrestricted.Core.Models.Enums.ECardType type = YuGiOh_Unrestricted.Core.Models.Enums.ECardType.Monster)
        {
            foreach (var seat in State.Seats)
            {
                Assert.Equal(DuelStatus.Applied, Select(seat, MakeDeck(seat, counts, type)).Status);
                Assert.Equal(DuelStatus.Applied, Act(seat, new(DuelAction.Ready)).Status);
            }
            Assert.True(State.Project(A).Started);
        }
    }

    private sealed class OnlineConnection(string id) : HubCallerContext
    {
        public override string ConnectionId => id;
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => null;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
}
