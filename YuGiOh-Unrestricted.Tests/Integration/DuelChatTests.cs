using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelChatTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ChatIsIsolatedByRoomAndDiscardedWhenTheDuelEnds()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false, outsider: true);
        Assert.False(await Send(duel.A, "before start"));
        await Assert.ThrowsAsync<HubException>(() => Send(duel.Outsider, "not a participant"));
        await Start(duel.A, duel.B);

        var initial = await duel.A.Sync();
        var seats = duel.Host.Services.GetRequiredService<MatchSeats>();
        var code = await seats.CreateAsync(new(Guid.Empty, duel.A.UserId, initial.Self.Name, DateTime.UtcNow), Stop);
        Assert.True(await seats.JoinAsync(code, new(Guid.Empty, duel.B.UserId, initial.Opponent!.Name, DateTime.UtcNow), Stop));
        var otherA = await duel.Open(duel.A.UserId, duel.A.DeckId);
        var otherB = await duel.Open(duel.B.UserId, duel.B.DeckId);
        await otherA.Join(code);
        await otherB.Join(code);
        await Start(otherA, otherB);

        const string text = "<script>alert('texto literal')</script>";
        Assert.False(await Send(duel.A, "  "));
        Assert.False(await Send(duel.A, new string('x', DuelChatMessage.MaxLength + 1)));
        Assert.True(await Send(duel.A, text));
        var received = await duel.B.WaitForView(view => view.Chat.Length == 1);
        var message = Assert.Single(received.Chat);
        Assert.Equal((initial.Self.Seat, initial.Self.Name, text), (message.Seat, message.Sender, message.Text));
        Assert.NotEqual(default, message.Time);
        Assert.Equal(initial.Log, received.Log);
        Assert.Equal(initial.Requests, received.Requests);
        Assert.Empty((await otherA.Sync()).Chat);
        Assert.True(await Send(otherB, "another room"));
        Assert.Equal(message, Assert.Single((await duel.A.Sync()).Chat));

        var rejoined = await duel.Reconnect(duel.B);
        Assert.Equal(message, Assert.Single((await rejoined.Sync()).Chat));
        Assert.True(await Send(rejoined, "reply"));
        var reply = await duel.A.WaitForView(view => view.Chat.Length == 2);
        Assert.Equal("reply", reply.Chat[1].Text);
        Assert.Equal(initial.Opponent.Seat, reply.Chat[1].Seat);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.EndDuel))).Status);
        var ended = await rejoined.WaitForView(view => view.Finished);
        Assert.Empty(ended.Chat);
        Assert.False(await Send(rejoined, "after end"));
        Assert.Equal("another room", Assert.Single((await otherA.Sync()).Chat).Text);
    }

    private static Task<bool> Send(DuelTestClient client, string message) =>
        client.Connection.InvokeAsync<bool>("SendChat", message, Stop);

    private static async Task Start(DuelTestClient first, DuelTestClient second)
    {
        foreach (var client in new[] { first, second })
        {
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.SelectDeck, Reference: client.DeckId))).Status);
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.Ready))).Status);
        }
    }
}
