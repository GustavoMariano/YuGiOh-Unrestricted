using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DuelConcurrencyTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoConnectionsDrawAndChangeLifeWhileCompetingForAnEmptySlot()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var draws = await Parallel(duel, new(DuelAction.Draw), new(DuelAction.Draw));
        Assert.All(draws, command => Assert.Equal(DuelStatus.Applied, command.Status));
        var life = await Parallel(duel, new(DuelAction.Life, Delta: -15), new(DuelAction.Life, Delta: 21));
        Assert.All(life, command => Assert.Equal(DuelStatus.Applied, command.Status));
        await duel.A.Act(new(DuelAction.Draw));
        var a = await duel.A.Sync();
        var firstMove = new DuelCommand(DuelAction.Move, Sequence: a.NextSequence, Reference: a.Self.Hand[0].Reference, Zone: ZoneType.FieldMonster, Slot: 2);
        var secondMove = firstMove with { Reference = a.Self.Hand[1].Reference };
        var contest = await Task.WhenAll(duel.A.Send(firstMove), duel.A.Send(secondMove));
        Assert.Single(contest, result => result.Status == DuelStatus.Applied);
        Assert.Single(contest, result => result.Status == DuelStatus.OutOfSequence);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Move,
            Reference: (await duel.A.Sync()).Self.Hand.Single().Reference, Zone: ZoneType.FieldMonster, Slot: 2))).Status);
        var final = await Both(duel);
        Assert.Equal(7985, final.Self.Life);
        Assert.Equal(8021, final.Opponent!.Life);
        Assert.Single(final.Self.Monsters.OfType<DuelCardView>());
        Assert.Equal(2, final.Self.Hand.Length + final.Opponent.Hand.Length);
        Assert.Single(final.Log, entry => entry.Message.Contains("move a card", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShuffleDrawAndRevocationFollowTheRoomOrder()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        var target = (await duel.B.Sync()).Self.Seat;
        var draw = new DuelCommand(DuelAction.Draw, Target: target);
        Assert.All(await Parallel(duel, draw, new(DuelAction.Shuffle)), result => Assert.Equal(DuelStatus.Applied, result.Status));
        Assert.Single((await duel.A.Sync()).Self.Hand);
        var race = await Parallel(duel, draw, new(DuelAction.SetPermission));
        Assert.Equal(DuelStatus.Applied, race[1].Status);
        var final = await Both(duel);
        Assert.False(final.Opponent!.AllowOpponent);
        var disable = Assert.Single(final.Log, entry => entry.Message.StartsWith("Disabled general permission", StringComparison.Ordinal));
        if (race[0].Status == DuelStatus.Applied)
        {
            Assert.Equal(2, final.Self.Hand.Length);
            Assert.True(final.Log.Last(entry => entry.Message.Contains("draw one card", StringComparison.Ordinal)).Number < disable.Number);
        }
        else
        {
            Assert.Equal(DuelStatus.Pending, race[0].Status);
            Assert.Single(final.Self.Hand);
            Assert.True(Assert.Single(final.Log, entry => entry.Message.StartsWith("Requested permission", StringComparison.Ordinal)).Number > disable.Number);
        }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("move")]
    [InlineData("disconnect")]
    public async Task ApprovalRacingWithCancellationMutationOrDisconnectCanOnlyApplyOnce(string competingChange)
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        await duel.A.Act(new(DuelAction.Draw));
        var a = await duel.A.Sync();
        var reference = a.Self.Hand.Single().Reference;
        var transfer = new DuelCommand(DuelAction.Move, Reference: (await duel.B.Sync()).Opponent!.Hand.Single().Reference, Zone: ZoneType.Hand);
        Assert.Equal(DuelStatus.Pending, (await duel.B.Act(transfer)).Status);
        var receipt = await duel.A.Sync();
        var request = Assert.Single(receipt.Requests).Id;
        var approve = new DuelCommand(DuelAction.Approve, receipt.NextSequence, Reference: request);
        DuelResult approval;
        if (competingChange == "disconnect")
        {
            var seats = duel.Host.Services.GetRequiredService<MatchSeats>();
            var runtime = duel.Host.Services.GetRequiredService<MatchRuntime>();
            var room = await seats.FindAsync(duel.Code, duel.A.UserId, Stop);
            Assert.NotNull(room);
            var connectionId = duel.B.Connection.ConnectionId!;
            var begin = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var detach = Task.Run(async () => { await begin.Task; await runtime.DetachAsync(room.Id, connectionId); }, Stop);
            var decide = Task.Run(async () => { await begin.Task; return await duel.A.Send(approve); }, Stop);
            begin.TrySetResult();
            approval = await decide;
            await detach;
        }
        else
        {
            var command = competingChange == "cancel" ? new(DuelAction.Cancel, Reference: request)
                : new DuelCommand(DuelAction.Move, Reference: reference, Zone: ZoneType.Graveyard);
            var race = competingChange == "cancel"
                ? await Parallel(duel, approve, command)
                : await Task.WhenAll(duel.A.Send(command with { Sequence = receipt.NextSequence }), duel.A.Send(approve));
            Assert.Single(race, result => result.Status == DuelStatus.Applied);
            approval = race[competingChange == "cancel" ? 0 : 1];
        }

        var final = await duel.A.Sync();
        Assert.Equal(12, Cards(final.Self) + Cards(final.Opponent!));
        Assert.Equal(approval.Status == DuelStatus.Applied ? 1 : 0, final.Opponent!.Hand.Length);
        Assert.DoesNotContain(final.Requests, item => item.Id == request && item.Status == PermissionStatus.Pending);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(approve)).Status);
        Assert.Equal(approval.Status == DuelStatus.Applied ? 1 : 0, final.Log.Count(entry => entry.Message.StartsWith("Approved and completed", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task EndAndDrawAreSerializedAndASeparateRoomStaysIndependent()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var seats = duel.Host.Services.GetRequiredService<MatchSeats>();
        var other = await seats.CreateAsync(new SessionIdentity(Guid.Empty, duel.A.UserId, "Alpha", DateTime.UtcNow.AddHours(1)), Stop);
        var extra = await duel.Open(duel.A.UserId, duel.A.DeckId);
        await extra.Join(other);
        var actions = Parallel(duel, new(DuelAction.EndDuel), new(DuelAction.Draw));
        Assert.Equal(DuelStatus.Applied, (await extra.Act(new(DuelAction.SelectDeck, Reference: duel.A.DeckId))).Status);
        var result = await actions;
        Assert.Equal(DuelStatus.Applied, result[0].Status);
        var ended = await Both(duel);
        Assert.True(ended.Finished);
        Assert.Equal(result[1].Status == DuelStatus.Applied ? 1 : 0, ended.Opponent!.Hand.Length);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Draw))).Status);
        Assert.Equal(ended.Log, (await duel.B.Sync()).Log);

        var untouched = await extra.Sync();
        Assert.False(untouched.Started);
        Assert.False(untouched.Finished);
        Assert.Empty(untouched.Log);
        Assert.Null(untouched.Opponent);
        Assert.Equal(6, untouched.Self.Deck.Length);
        await Assert.ThrowsAsync<HubException>(() => extra.Connection.InvokeAsync<DuelView>("RequestSync", duel.Code, Stop));
    }

    private static async Task<DuelResult[]> Parallel(DuelFixture duel, DuelCommand first, DuelCommand second)
    {
        var a = await duel.A.Sync();
        var b = await duel.B.Sync();
        return await Task.WhenAll(duel.A.Send(first with { Sequence = a.NextSequence }), duel.B.Send(second with { Sequence = b.NextSequence }));
    }

    private static async Task<DuelView> Both(DuelFixture duel)
    {
        var a = await duel.A.Sync();
        var b = await duel.B.Sync();
        Assert.Equal(a.Revision, b.Revision);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(12, Cards(a.Self) + Cards(a.Opponent!));
        Assert.Equal(Cards(b.Self), Cards(a.Opponent!));
        return a;
    }

    private static int Cards(DuelPlayerView seat) => seat.Deck.Length + seat.Hand.Length + seat.Graveyard.Length + seat.Banished.Length +
        seat.Monsters.OfType<DuelCardView>().Count() + seat.Spells.OfType<DuelCardView>().Count() + (seat.Field is null ? 0 : 1);
}
