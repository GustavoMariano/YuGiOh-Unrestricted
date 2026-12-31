using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelTurnTests
{
    [Fact]
    public async Task BothPlayersReceiveTheTurnAndReconnectKeepsIt()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var first = await duel.A.Sync();
        var second = await duel.B.Sync();
        Assert.Equal(1, first.TurnNumber);
        Assert.Equal(first.TurnNumber, second.TurnNumber);
        Assert.Equal(first.TurnSeat, second.TurnSeat);
        Assert.Contains(first.TurnSeat, new[] { first.Self.Seat, second.Self.Seat });
        var (active, waiting) = first.TurnSeat == first.Self.Seat ? (duel.A, duel.B) : (duel.B, duel.A);
        Assert.Equal(DuelStatus.Rejected, (await waiting.Act(new(DuelAction.EndTurn, TurnNumber: 1))).Status);
        Assert.Equal(DuelStatus.Applied, (await waiting.Act(new(DuelAction.Draw))).Status);

        Assert.Equal(DuelStatus.Applied, (await active.Act(new(DuelAction.EndTurn, TurnNumber: 1))).Status);
        var pushed = await waiting.WaitForView(view => view.TurnNumber == 2);
        Assert.Equal(pushed.Self.Seat, pushed.TurnSeat);
        var activeUpdate = await active.WaitForView(view => view.TurnNumber == 2);
        Assert.Equal(pushed.TurnSeat, activeUpdate.TurnSeat);
        var entry = Assert.Single(pushed.Log, entry => entry.Text is { Id: DuelLogTextId.TurnStarted, TurnNumber: 2 });
        Assert.Equal(pushed.Self.Seat, entry.Seat);
        Assert.Equal("Started turn 2.", DuelText.Log(UiText.English, entry).Value);
        Assert.Equal("Iniciou o turno 2.", DuelText.Log(UiText.In("pt-BR"), entry).Value);

        var rejoined = await duel.Reconnect(waiting);
        var restored = await rejoined.Sync();
        Assert.Equal(2, restored.TurnNumber);
        Assert.Equal(restored.Self.Seat, restored.TurnSeat);
        Assert.Equal(DuelStatus.Applied, (await rejoined.Act(new(DuelAction.EndTurn, TurnNumber: 2))).Status);
        Assert.Equal(activeUpdate.Self.Seat, (await active.WaitForView(view => view.TurnNumber == 3)).TurnSeat);
    }

    [Fact]
    public async Task StaleAndConcurrentCommandsCannotAdvanceTheSameTurnTwice()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false);
        Assert.Equal(0, (await duel.A.Sync()).TurnNumber);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.EndTurn, TurnNumber: 1))).Status);
        foreach (var client in new[] { duel.A, duel.B })
        {
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.SelectDeck, Reference: client.DeckId))).Status);
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.Ready))).Status);
        }

        var first = await duel.A.Sync();
        var second = await duel.B.Sync();
        var command = new DuelCommand(DuelAction.EndTurn, TurnNumber: 1);
        var race = await Task.WhenAll(duel.A.Send(command with { Sequence = first.NextSequence }),
            duel.B.Send(command with { Sequence = second.NextSequence }));
        Assert.Equal(first.TurnSeat == first.Self.Seat ? DuelStatus.Applied : DuelStatus.Rejected, race[0].Status);
        Assert.Equal(first.TurnSeat == second.Self.Seat ? DuelStatus.Applied : DuelStatus.Rejected, race[1].Status);
        var updated = await duel.A.Sync();
        Assert.Equal(2, updated.TurnNumber);
        Assert.Equal(new long?[] { 1, 2 }, updated.Log.Where(entry => entry.Text?.Id == DuelLogTextId.TurnStarted)
            .Select(entry => entry.Text!.TurnNumber));
        var active = updated.TurnSeat == updated.Self.Seat ? duel.A : duel.B;
        Assert.Equal(DuelStatus.Rejected, (await active.Act(command)).Status);
        Assert.Equal(DuelStatus.Applied, (await active.Act(new(DuelAction.EndDuel))).Status);
        Assert.Equal(DuelStatus.Rejected, (await active.Act(command with { TurnNumber = 2 })).Status);
        Assert.Equal(2, (await active.Sync()).TurnNumber);
    }
}
