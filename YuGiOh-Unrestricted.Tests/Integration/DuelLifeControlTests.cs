using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelLifeControlTests
{
    [Fact]
    public async Task BothParticipantsCanChangeEitherTotalInEitherDirectionWithoutCardPermission()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(outsider: true);
        var initial = await duel.A.Sync();
        var alpha = initial.Self.Seat;
        var beta = initial.Opponent!.Seat;
        foreach (var actor in new[] { duel.A, duel.B })
        foreach (var target in new[] { alpha, beta })
        {
            Assert.Equal(DuelStatus.Applied, (await actor.Act(new(DuelAction.Life, Target: target, Delta: 200))).Status);
            Assert.Equal(DuelStatus.Applied, (await actor.Act(new(DuelAction.Life, Target: target, Delta: -150))).Status);
        }
        foreach (var target in new[] { alpha, beta })
            await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Send(new(DuelAction.Life, Sequence: 1, Target: target, Delta: 100)));
        var rooms = duel.Host.Services.GetRequiredService<MatchSeats>();
        var other = await rooms.CreateAsync(new SessionIdentity(Guid.Empty, duel.Outsider.UserId,
            "Unseated", DateTime.UtcNow.AddHours(1)), TestContext.Current.CancellationToken);
        await duel.Outsider.Join(other);
        await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Join(duel.Code));
        await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Connection.InvokeAsync<DuelView>(
            "RequestSync", duel.Code, TestContext.Current.CancellationToken));

        var first = await duel.A.Sync();
        var peer = await duel.B.Sync();
        Assert.Equal(8100, first.Self.Life);
        Assert.Equal(8100, peer.Self.Life);
        Assert.Empty(first.Requests);
        Assert.Equal(first.Log, peer.Log);
        var entries = first.Log.Skip(initial.Log.Length).ToArray();
        Assert.Equal(8, entries.Length);
        var crossSeat = entries[2];
        Assert.Equal(alpha, crossSeat.Seat);
        Assert.Equal("Alpha", crossSeat.Name);
        Assert.Equal("Beta", crossSeat.Text?.TargetPlayer);
        Assert.Equal("Changed Beta's life points from 8000 to 8200.", DuelText.Log(UiText.English, crossSeat).Value);
        Assert.Equal("Alterou os pontos de vida de Beta de 8000 para 8200.", DuelText.Log(UiText.In("pt-BR"), crossSeat).Value);
    }
}
