using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Pages;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DuelLifecycleTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AResponseFreeSendCanBeReconciledAfterTransportReplacement()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var initial = await duel.A.Sync();
        var draw = new DuelCommand(DuelAction.Draw, initial.NextSequence);
        // SignalR SendAsync supplies no invocation completion. The peer confirms the commit instead.
        await duel.A.Connection.SendAsync("Execute", draw, Stop);
        var observed = await duel.B.WaitForView(view => view.Opponent?.Hand.Length == 1);
        await duel.A.Connection.StopAsync(Stop);
        await duel.B.WaitForView(view => view.Opponent?.Presence == DuelPresence.Reconnecting);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Life, Delta: -29))).Status);

        var resumed = await duel.Open(duel.A.UserId, duel.A.DeckId);
        var joined = await resumed.Resume(duel.Code, initial.Generation);
        Assert.True(joined.Started);
        Assert.Equal(initial.Generation, joined.Generation);
        Assert.True(joined.Revision > observed.Revision);
        Assert.Equal(draw.Sequence + 1, joined.NextSequence);
        Assert.Equal(new DuelReceipt(draw.Sequence, DuelStatus.Applied, "Action completed."), joined.LastCommand);
        Assert.Equal(initial.Self.Deck[1..], joined.Self.Deck);
        Assert.Equal(initial.Self.Deck[0].Details, Assert.Single(joined.Self.Hand).Details);
        Assert.Equal(7971, joined.Opponent!.Life);
        Assert.Single(joined.Opponent.Hand);
        Assert.Equal(DuelStatus.OutOfSequence, (await resumed.Send(draw)).Status);
        Assert.Equal(DuelStatus.OutOfSequence, (await resumed.Send(draw with { Action = DuelAction.Coin })).Status);
        var roll = new DuelCommand(DuelAction.Dice, joined.NextSequence);
        Assert.Equal(DuelStatus.Applied, (await resumed.Send(roll)).Status);
        var rolled = await resumed.Sync();
        Assert.Equal(DuelStatus.OutOfSequence, (await resumed.Send(roll)).Status);
        Assert.Equal(rolled.Dice, (await duel.B.Sync()).Dice);
        Assert.Equal(rolled.Log, (await duel.B.Sync()).Log);
        Assert.Single(rolled.Log, item => item.Message.Contains("duel started", StringComparison.Ordinal));
        Assert.Single(rolled.Log, item => item.Seat == initial.Self.Seat && item.Message.Contains("draw one card", StringComparison.Ordinal));

        var rejected = await resumed.Act(new(DuelAction.Life, Delta: int.MaxValue));
        Assert.Equal(DuelStatus.Rejected, rejected.Status);
        await resumed.Connection.StopAsync(Stop);
        var next = await duel.Open(duel.A.UserId, duel.A.DeckId);
        var recovered = await next.Resume(duel.Code, initial.Generation);
        Assert.Equal(DuelStatus.Rejected, recovered.LastCommand!.Status);
        Assert.Equal(rejected.NextSequence, recovered.NextSequence);
        Assert.Equal(rolled.Log, recovered.Log);
    }

    [Fact]
    public async Task AReplacedTabCannotReclaimTheSeatOrClearTheLatestTransport()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var old = await duel.A.Sync();
        var id = duel.A.Connection.ConnectionId!;
        var fresh = await duel.Open(duel.A.UserId, duel.A.DeckId);
        await fresh.Join(duel.Code);
        var current = await fresh.Sync();
        Assert.True(current.Generation > old.Generation);
        var runtime = duel.Host.Services.GetRequiredService<MatchRuntime>();
        var room = await Room(duel);
        await runtime.DetachAsync(room.Id, id);
        await runtime.LeavePageAsync(room.Id, duel.A.UserId, old.Generation, id, reconnecting: true);
        Assert.Equal(DuelPresence.Connected, (await duel.B.Sync()).Opponent!.Presence);
        await Assert.ThrowsAnyAsync<Exception>(() => duel.A.Send(new(DuelAction.Draw, old.NextSequence)));

        var attempts = new[] { await duel.Open(duel.A.UserId, duel.A.DeckId), await duel.Open(duel.A.UserId, duel.A.DeckId) };
        await Task.WhenAll(attempts.Select(async attempt =>
        {
            var error = await Assert.ThrowsAsync<HubException>(() => attempt.Resume(duel.Code, old.Generation));
            Assert.Contains(MatchRuntime.Replaced, error.Message);
        }));
        var result = await fresh.Act(new(DuelAction.Draw));
        Assert.Equal(DuelStatus.Applied, result.Status);
        Assert.Single((await fresh.Sync()).Self.Hand);

        var resumed = await Task.WhenAll(attempts.Select(async attempt =>
        {
            try { return await attempt.Resume(duel.Code, current.Generation); }
            catch (Exception error) when (error is HubException or InvalidOperationException or TaskCanceledException) { return null; }
        }));
        Assert.Contains(resumed, item => item?.Generation == current.Generation);
        var bindings = await Task.WhenAll(attempts.Select(async attempt =>
        {
            try { return await attempt.Sync(); }
            catch (Exception error) when (error is HubException or InvalidOperationException or TaskCanceledException) { return null; }
        }));
        Assert.Single(bindings, binding => binding is { Self.Online: true });
        Assert.Single((await duel.B.Sync()).Opponent!.Hand);
    }

    [Fact]
    public async Task CircuitLossClosesAccessEvenWhileTheInternalTransportWasValid()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var initial = await duel.A.Sync();
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.View, Target: initial.Self.Seat, Zone: ZoneType.Deck))).Status);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(new(DuelAction.View, Target: initial.Opponent!.Seat, Zone: ZoneType.Deck))).Status);
        var visible = await duel.B.Sync();
        Assert.NotEmpty(Assert.Single(visible.Views).Cards!);
        var connection = duel.A.Connection.ConnectionId!;
        var runtime = duel.Host.Services.GetRequiredService<MatchRuntime>();
        await runtime.LeavePageAsync((await Room(duel)).Id, duel.A.UserId, initial.Generation, connection, reconnecting: true);
        var disconnected = await duel.B.Sync();
        Assert.Empty(disconnected.Views);
        Assert.Contains(disconnected.Requests, request => request.Status == PermissionStatus.Canceled);
        Assert.False(disconnected.Opponent!.AllowOpponent);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Draw, Target: initial.Self.Seat))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw))).Status);

        var resumed = await duel.Open(duel.A.UserId, duel.A.DeckId);
        var latest = await resumed.Resume(duel.Code, initial.Generation);
        Assert.Empty(latest.Views);
        Assert.False(latest.Self.AllowOpponent);
        Assert.Single(latest.Opponent!.Hand);
        var cursor = new DuelProjectionCursor(visible.Code);
        Assert.True(cursor.Accept(visible, visible.Generation, resync: true));
        Assert.True(cursor.Accept(disconnected, visible.Generation));
        Assert.False(cursor.Accept(visible, visible.Generation));
        Assert.False(cursor.Accept(disconnected with { Generation = visible.Generation + 1 }, visible.Generation));
        Assert.False(cursor.Accept(disconnected with { Code = "B0B000", Revision = long.MaxValue }, visible.Generation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConnectedPlayerCancelsRetentionAndBothOfflineExpireAtTheDeadline(bool end)
    {
        var clock = new ManualClock();
        await using var duel = new DuelFixture(new ApplicationTests.TestHost { Clock = clock });
        await duel.Initialize();
        var runtime = duel.Host.Services.GetRequiredService<MatchRuntime>();
        var room = await Room(duel);
        if (end) Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.EndDuel))).Status);
        var initial = await duel.A.Sync();
        var b = await duel.B.Sync();
        await runtime.DetachAsync(room.Id, duel.A.Connection.ConnectionId!);
        clock.Advance(25);
        await runtime.SweepAsync(Stop);
        Assert.Equal(1, runtime.RoomCount);
        Assert.Equal(DuelPresence.Disconnected, (await duel.B.Sync()).Opponent!.Presence);

        await runtime.DetachAsync(room.Id, duel.B.Connection.ConnectionId!);
        clock.Advance(19);
        await runtime.SweepAsync(Stop);
        var returning = await duel.Open(duel.A.UserId, duel.A.DeckId);
        var reentered = await returning.Resume(duel.Code, initial.Generation);
        Assert.Equal(initial.Log, reentered.Log);
        Assert.Equal(end, reentered.Finished);
        clock.Advance(21);
        await runtime.SweepAsync(Stop);
        Assert.Equal(1, runtime.RoomCount);

        await runtime.DetachAsync(room.Id, returning.Connection.ConnectionId!);
        clock.Advance(20);
        var late = await duel.Open(duel.B.UserId, duel.B.DeckId);
        var sweep = runtime.SweepAsync(Stop);
        var refusal = await Assert.ThrowsAsync<HubException>(() => late.Resume(duel.Code, b.Generation));
        await sweep;
        Assert.Contains(MatchRuntime.Expired, refusal.Message);
        Assert.Equal(0, runtime.RoomCount);
        await Assert.ThrowsAsync<HubException>(() => late.Join(duel.Code));
        Assert.Equal(MatchRuntimeStatus.Expired, await duel.Host.Services.GetRequiredService<MatchSeats>().GetStatusAsync(room.Id, Stop));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewHostDoesNotRecreateAPreviouslyStartedBattle(bool finish)
    {
        var path = Path.Combine(Path.GetTempPath(), $"ygo-restart-{Guid.NewGuid():N}.sqlite");
        try
        {
            string code;
            string waiting;
            Guid account;
            Guid deckId;
            await using (var fixture = new DuelFixture(new ApplicationTests.TestHost { DatabasePath = path }))
            {
                await fixture.Initialize();
                if (finish) Assert.Equal(DuelStatus.Applied, (await fixture.A.Act(new(DuelAction.EndDuel))).Status);
                code = fixture.Code;
                account = fixture.A.UserId;
                deckId = fixture.A.DeckId;
                var seats = fixture.Host.Services.GetRequiredService<MatchSeats>();
                waiting = await seats.CreateAsync(new SessionIdentity(Guid.Empty, account, "Alpha", DateTime.UtcNow.AddHours(1)), Stop);
            }
            await using var restarted = new ApplicationTests.TestHost { DatabasePath = path };
            await restarted.MigrateAsync(Stop);
            await using var client = await DuelTestClient.ConnectAsync(restarted, account, deckId);
            var error = await Assert.ThrowsAsync<HubException>(() => client.Join(code));
            Assert.Contains(MatchRuntime.Interrupted, error.Message);
            await client.Join(waiting);
            var view = await client.Sync();
            Assert.False(view.Started);
            Assert.Empty(view.Self.Deck);
        }
        finally { File.Delete(path); }
    }

    private static async Task<MatchRoster> Room(DuelFixture duel)
    {
        var roster = await duel.Host.Services.GetRequiredService<MatchSeats>().FindAsync(duel.Code, duel.A.UserId, Stop);
        return Assert.IsType<MatchRoster>(roster);
    }

    private sealed class ManualClock : TimeProvider
    {
        private readonly DateTimeOffset _origin = DateTimeOffset.UtcNow;
        private long _seconds;
        public override DateTimeOffset GetUtcNow() => _origin.AddSeconds(Interlocked.Read(ref _seconds));
        public void Advance(int seconds) => Interlocked.Add(ref _seconds, seconds);
    }
}
