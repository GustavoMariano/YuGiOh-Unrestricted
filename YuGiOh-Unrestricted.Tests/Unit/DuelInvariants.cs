using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;

namespace YuGiOh_Unrestricted.Tests.Unit;

internal static class DuelInvariants
{
    internal sealed record Instance(Guid Id, Guid CatalogId, int Origin);
    internal sealed record Position(int Seat, ZoneType Zone, int Index, Guid Id, Guid Visible, Guid Hidden,
        bool FaceDown, bool Defense, bool Revealed);

    private static IEnumerable<(DuelSeat Seat, DuelZone Zone, int Index, DuelCard Card)> Located(DuelState state) =>
        from seat in state.Seats
        from zone in seat.Zones.Values
        from item in zone.Cards.Select((card, index) => (card, index))
        where item.card is not null
        select (seat, zone, item.index, item.card);

    public static Instance[] Instances(DuelState state) => Located(state)
        .Select(x => new Instance(x.Card.InstanceId, x.Card.CatalogId, x.Card.OriginSeat)).OrderBy(x => x.Id).ToArray();

    public static Position[] Positions(DuelState state) => Located(state)
        .Select(x => new Position(x.Seat.Number, x.Zone.Type, x.Index, x.Card.InstanceId, x.Card.Reference, x.Card.HiddenReference,
            x.Card.FaceDown, x.Card.Defense, x.Card.Revealed)).ToArray();

    public static void Check(DuelState state, Instance[] original)
    {
        var all = Located(state).ToArray();
        Assert.Equal(original, Instances(state));
        Assert.Equal(all.Length, all.Select(x => x.Card.InstanceId).Distinct().Count());
        Assert.Equal(all.Length * 2, all.SelectMany(x => new[] { x.Card.Reference, x.Card.HiddenReference }).Distinct().Count());
        Assert.All(all, x =>
        {
            Assert.NotEqual(Guid.Empty, x.Card.InstanceId);
            Assert.NotEqual(Guid.Empty, x.Card.CatalogId);
            Assert.NotEqual(x.Card.InstanceId, x.Card.Reference);
            Assert.NotEqual(x.Card.InstanceId, x.Card.HiddenReference);
            Assert.InRange(x.Card.OriginSeat, 1, 2);
            if (x.Zone.Type is ZoneType.Deck or ZoneType.ExtraDeck)
            {
                Assert.True(x.Card.FaceDown);
                Assert.False(x.Card.Revealed);
            }
            if (x.Zone.Type == ZoneType.Hand) Assert.False(x.Card.FaceDown);
            if (x.Zone.Type is ZoneType.Graveyard or ZoneType.Banished or ZoneType.FieldMagic)
            {
                Assert.False(x.Card.FaceDown);
                Assert.True(x.Card.Revealed);
            }
            if (x.Zone.Type != ZoneType.FieldMonster) Assert.False(x.Card.Defense);
        });

        var projections = state.Seats.Select(state.Project).ToArray();
        foreach (var self in state.Seats)
        {
            var view = projections.Single(p => p.Self.Seat == self.Number);
            Assert.Equal(state.Revision, view.Revision);
            Assert.Equal(self.NextSequence, view.NextSequence);
            Assert.Equal(self.AllowOpponent, view.Self.AllowOpponent);
            var enemy = state.Seats.Single(s => s != self);
            foreach (var zone in self.Zones.Values) CheckZone(zone, ReadZone(view.Self, zone.Type), owner: true);
            foreach (var zone in enemy.Zones.Values.Where(zone => zone.Type != ZoneType.ExtraDeck))
                CheckZone(zone, ReadZone(view.Opponent!, zone.Type), owner: false);
            Assert.Equal(enemy.Zones[ZoneType.ExtraDeck].Cards.Count, view.Opponent!.ExtraDeckCount);
            if (!view.Views.Any(shared => shared.RequestedBy == self.Number && shared.SummaryText?.Zone == ZoneType.ExtraDeck))
                Assert.Empty(view.Opponent.ExtraDeck);
            Assert.Equal(Enumerable.Range(1, view.Log.Length).Select(number => (long)number), view.Log.Select(item => item.Number));
            Assert.Equal(view.Log, projections.Single(p => p.Self.Seat == enemy.Number).Log);
            Assert.All(view.Requests, request =>
            {
                Assert.NotEqual(request.RequestedBy, request.Affected);
                Assert.Contains(state.Seats, seat => seat.Number == request.RequestedBy);
                Assert.Contains(state.Seats, seat => seat.Number == request.Affected);
            });
            foreach (var shared in view.Views)
            {
                Assert.NotEqual(shared.RequestedBy, shared.Affected);
                if (shared.RequestedBy != self.Number) Assert.Null(shared.Cards);
                else Assert.NotEmpty(shared.Cards!);
                Assert.Contains(projections.Single(p => p.Self.Seat == enemy.Number).Views, item => item.Id == shared.Id);
            }
        }
    }

    private static void CheckZone(DuelZone zone, DuelCardView?[] projected, bool owner)
    {
        var slots = DuelZones.Slots(zone.Type);
        if (slots > 0) Assert.Equal(slots, zone.Cards.Count);
        else Assert.All(zone.Cards, Assert.NotNull);
        Assert.Equal(zone.Cards.Count, projected.Length);
        var expected = zone.Cards.Select(card => card?.Project(owner, zone.Type));
        if (!owner && zone.Type is ZoneType.Hand or ZoneType.Deck) expected = expected.OrderBy(card => card!.Reference);
        Assert.Equal(expected, projected);
        if (zone.Type is ZoneType.Graveyard or ZoneType.Banished or ZoneType.FieldMagic)
            Assert.All(projected.OfType<DuelCardView>(), card =>
            {
                Assert.NotNull(card.Details);
                Assert.False(card.FaceDown);
                Assert.True(card.Published);
            });

        if (!owner)
        {
            foreach (var hidden in zone.Cards.OfType<DuelCard>().Where(card => zone.Type == ZoneType.Deck ||
                         !card.Revealed || (zone.Type != ZoneType.Hand && card.FaceDown)))
            {
                Assert.Null(Assert.Single(projected.OfType<DuelCardView>(), card => card.Reference == hidden.HiddenReference).Details);
                Assert.DoesNotContain(projected.OfType<DuelCardView>(), card => card.Reference == hidden.Reference);
            }
        }
    }

    private static DuelCardView?[] ReadZone(DuelPlayerView view, ZoneType zone) => zone switch
    {
        ZoneType.Deck => view.Deck,
        ZoneType.ExtraDeck => view.ExtraDeck,
        ZoneType.Hand => view.Hand,
        ZoneType.Graveyard => view.Graveyard,
        ZoneType.Banished => view.Banished,
        ZoneType.FieldMonster => view.Monsters,
        ZoneType.FieldSpellTrap => view.Spells,
        _ => [view.Field]
    };
}
