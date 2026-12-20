using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DuelPermissionsTests
{
    [Fact]
    public async Task OutsiderCannotSubscribeSyncOrExecuteAndForeignDeckCannotBeSelected()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false, outsider: true);
        var connection = duel.Outsider.Connection;
        await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Join(duel.Code));
        await Assert.ThrowsAsync<HubException>(() => connection.InvokeAsync<DuelView>("RequestSync", duel.Code, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Send(new(DuelAction.Life, Sequence: 1, Delta: -1)));
        Assert.False(duel.Outsider.Updates.Reader.TryRead(out _));

        var result = await duel.A.Act(new(DuelAction.SelectDeck, Reference: duel.B.DeckId));
        Assert.Equal(DuelStatus.Rejected, result.Status);
        Assert.Empty((await duel.A.Sync()).Self.Deck);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.SelectDeck, Reference: duel.A.DeckId))).Status);
        Assert.NotEmpty((await duel.A.Sync()).Self.Deck);
    }

    [Fact]
    public async Task GeneralPermissionsCanBeRevokedIndependentlyOfLifeChanges()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var first = await duel.A.Sync();
        var secondSeat = first.Opponent!.Seat;
        Assert.False(first.Self.AllowOpponent);
        Assert.False(first.Opponent.AllowOpponent);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        var permission = await duel.A.Sync();
        Assert.False(permission.Self.AllowOpponent);
        Assert.True(permission.Opponent!.AllowOpponent);
        Assert.All(permission.Opponent.Deck, card => Assert.Null(card.Details));

        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw, Target: secondSeat))).Status);
        Assert.Single((await duel.A.Sync()).Self.Hand);
        Assert.Empty((await duel.B.Sync()).Self.Hand);
        var firstSeat = permission.Self.Seat;
        Assert.Equal(DuelStatus.Pending, (await duel.B.Act(new(DuelAction.Draw, Target: firstSeat))).Status);
        Assert.Single((await duel.A.Sync()).Self.Hand);
        Assert.Empty((await duel.B.Sync()).Self.Hand);

        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Life, Target: secondSeat, Delta: -100))).Status);
        Assert.Equal(7900, (await duel.B.Sync()).Self.Life);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: false))).Status);
        Assert.False((await duel.A.Sync()).Opponent!.AllowOpponent);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(new(DuelAction.Draw, Target: secondSeat))).Status);
        Assert.Single((await duel.A.Sync()).Self.Hand);
        Assert.Empty((await duel.B.Sync()).Self.Hand);
    }

    [Fact]
    public async Task OnlyAffectedSeatCanDecideAndRetriedConcurrentApprovalExecutesOnce()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var enemy = (await duel.A.Sync()).Opponent!;
        var draw = new DuelCommand(DuelAction.Draw, Target: enemy.Seat);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(draw)).Status);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(draw)).Status);
        var request = Assert.Single((await duel.B.Sync()).Requests);
        Assert.Empty((await duel.B.Sync()).Self.Hand);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Approve, Reference: request.Id))).Status);

        var sequence = (await duel.B.Sync()).NextSequence;
        var approve = new DuelCommand(DuelAction.Approve, Sequence: sequence, Reference: request.Id);
        var results = await Task.WhenAll(duel.B.Send(approve), duel.B.Send(approve));
        Assert.Single(results, item => item.Status == DuelStatus.Applied);
        Assert.Single(results, item => item.Status == DuelStatus.OutOfSequence);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(approve)).Status);
        var current = await duel.B.Sync();
        Assert.Empty(current.Self.Hand);
        Assert.Single((await duel.A.Sync()).Self.Hand);
        Assert.Single(current.Log, entry => entry.Message.Contains("Completed action to draw", StringComparison.Ordinal));
        Assert.Single(current.Log, entry => entry.Message.StartsWith("Requested permission", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeclinedCanceledAndStaleRequestsCannotBeExecuted()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var target = (await duel.A.Sync()).Opponent!.Seat;
        var draw = new DuelCommand(DuelAction.Draw, Target: target);

        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(draw)).Status);
        var first = Assert.Single((await duel.B.Sync()).Requests).Id;
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Decline, Reference: first))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: first))).Status);

        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(draw)).Status);
        var second = Assert.Single((await duel.B.Sync()).Requests, item => item.Status == PermissionStatus.Pending).Id;
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Cancel, Reference: second))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: second))).Status);
        Assert.Empty((await duel.B.Sync()).Self.Hand);

        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(draw)).Status);
        var stale = Assert.Single((await duel.B.Sync()).Requests, item => item.Status == PermissionStatus.Pending).Id;
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Shuffle))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: stale))).Status);
        var current = await duel.B.Sync();
        Assert.Equal(PermissionStatus.Stale, current.Requests.Single(item => item.Id == stale).Status);
        Assert.Empty(current.Self.Hand);
        Assert.DoesNotContain(current.Log, entry => entry.Message.StartsWith("Approved", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OccupiedSlotAndInvalidDestinationNeverRemoveCards()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw))).Status);
        var cards = (await duel.A.Sync()).Self.Hand;
        var first = new DuelCommand(DuelAction.Move, Reference: cards[0].Reference, Zone: ZoneType.FieldMonster, Enabled: true, Defense: true);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(first)).Status);
        var second = first with { Reference = cards[1].Reference };
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(second)).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(second with { Slot = -1 })).Status);
        var state = await duel.A.Sync();
        Assert.Single(state.Self.Hand);
        Assert.Single(state.Self.Monsters.OfType<DuelCardView>());
        Assert.Equal(6, state.Self.Deck.Length + state.Self.Hand.Length + state.Self.Monsters.OfType<DuelCardView>().Count());
        Assert.Single(state.Log, entry => entry.Message.Contains("move a card", StringComparison.Ordinal));
    }
}
