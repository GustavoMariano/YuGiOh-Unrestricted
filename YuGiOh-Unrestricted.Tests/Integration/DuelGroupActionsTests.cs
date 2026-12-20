using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelGroupActionsTests
{
    [Fact]
    public async Task DrawUsesTheTopCardsAndRejectsInsufficientQuantityWithoutDealingAny()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var start = await duel.A.Sync();
        var expected = start.Self.Deck.Take(3).Select(card => card.Details!.Name).ToArray();
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw, Quantity: 3))).Status);
        var drawn = await duel.A.Sync();
        Assert.Equal(expected, drawn.Self.Hand.Select(card => card.Details!.Name));
        Assert.Equal(3, drawn.Self.Deck.Length);
        Assert.Equal(3, drawn.Log[^1].Text!.Summary!.Count);
        Assert.Contains("comprar 3 cartas", DuelText.Log(UiText.In("pt-BR"), drawn.Log[^1]).Value);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Draw, Quantity: 4))).Status);
        var rejected = await duel.A.Sync();
        Assert.Equal(drawn.Self.Deck, rejected.Self.Deck);
        Assert.Equal(drawn.Self.Hand, rejected.Self.Hand);
        Assert.Equal(drawn.Log, rejected.Log);
        Assert.All((await duel.B.Sync()).Opponent!.Hand, card => Assert.Null(card.Details));
    }

    [Fact]
    public async Task GroupMovementKeepsSelectionOrderAndRejectsInvalidGroupsAtomically()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw, Quantity: 3))).Status);
        var start = await duel.A.Sync();
        var first = start.Self.Hand[2];
        var second = start.Self.Hand[0];
        var request = new DuelCommand(DuelAction.Move, Zone: ZoneType.Deck, DeckPosition: DeckPosition.Bottom,
            Selection: [first.Reference, second.Reference]);
        foreach (var invalid in new[]
        {
            request with { Selection = [first.Reference, Guid.NewGuid()] },
            request with { Selection = [first.Reference, first.Reference] },
            request with { Selection = [first.Reference, start.Self.Deck[0].Reference] },
            request with { Zone = ZoneType.FieldMonster, DeckPosition = DeckPosition.Top },
        })
        {
            Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(invalid)).Status);
            var state = await duel.A.Sync();
            Assert.Equal(start.Self.Hand, state.Self.Hand);
            Assert.Equal(start.Self.Deck, state.Self.Deck);
            Assert.Equal(start.Log, state.Log);
        }
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(request)).Status);
        var after = await duel.A.Sync();
        Assert.Equal(start.Self.Hand[1], Assert.Single(after.Self.Hand));
        Assert.Equal(new[] { first.Details!.Name, second.Details!.Name },
            after.Self.Deck.TakeLast(2).Select(card => card.Details!.Name));
        Assert.Equal(2, after.Log[^1].Text!.Summary!.Count);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(request)).Status);
        Assert.Equal(after.Self.Deck, (await duel.A.Sync()).Self.Deck);
    }

    [Fact]
    public async Task OpponentDrawAndGroupTransferRequireCurrentPermissionForEveryCard()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var start = await duel.A.Sync();
        var opponent = start.Opponent!.Seat;
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(new(DuelAction.Draw, Target: opponent, Quantity: 3))).Status);
        var pendingDraw = Assert.Single((await duel.B.Sync()).Requests);
        Assert.Empty((await duel.B.Sync()).Self.Hand);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: pendingDraw.Id))).Status);
        var drawer = await duel.A.Sync();
        Assert.Equal(3, drawer.Self.Hand.Length);
        Assert.All(drawer.Self.Hand, card => Assert.StartsWith("Beta-hidden", card.Details?.Name));
        Assert.Empty(drawer.Opponent!.Hand);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw, Quantity: 3))).Status);
        var observed = (await duel.A.Sync()).Opponent!.Hand;
        Assert.Equal(3, observed.Length);
        Assert.All(observed, card => Assert.Null(card.Details));
        var group = new DuelCommand(DuelAction.Move, Zone: ZoneType.Graveyard, Selection: observed.Take(2).Select(card => card.Reference).ToArray());
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group)).Status);
        var senderRequest = Assert.Single((await duel.A.Sync()).Requests, item => item.Status == PermissionStatus.Pending);
        var owner = await duel.B.Sync();
        var ownerRequest = Assert.Single(owner.Requests, item => item.Status == PermissionStatus.Pending);
        Assert.All(Assert.IsType<string?[]>(senderRequest.SelectedCardNames), name => Assert.Null(name));
        Assert.All(Assert.IsType<string?[]>(ownerRequest.SelectedCardNames), name => Assert.StartsWith("Beta-hidden", name));

        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Move, Reference: owner.Self.Hand[0].Reference,
            Zone: ZoneType.Graveyard))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: ownerRequest.Id))).Status);
        var afterStale = await duel.B.Sync();
        Assert.Single(afterStale.Self.Graveyard);
        Assert.Equal(2, afterStale.Self.Hand.Length);
        Assert.Empty((await duel.A.Sync()).Self.Graveyard);

        var remaining = (await duel.A.Sync()).Opponent!.Hand.Select(card => card.Reference).ToArray();
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group with { Selection = remaining })).Status);
        var current = Assert.Single((await duel.B.Sync()).Requests, item => item.Status == PermissionStatus.Pending);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: current.Id))).Status);
        Assert.Equal(3, (await duel.A.Sync()).Opponent!.Graveyard.Length);
        Assert.Empty((await duel.B.Sync()).Self.Hand);
        Assert.Equal((await duel.B.Sync()).Log, (await duel.A.Sync()).Log);
    }
}
