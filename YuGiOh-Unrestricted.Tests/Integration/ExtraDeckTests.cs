using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class ExtraDeckTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SeparateCompositionPersistsAndOnlyMainUsesTheThreeCopyLimit()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(false);
        await using var scope = duel.Host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var decks = scope.ServiceProvider.GetRequiredService<IDeckService>();
        var card = new Card { Name = "Extra test trap", Type = ECardType.Trap };
        db.Cards.Add(card);
        await db.SaveChangesAsync(Stop);
        var owner = duel.A.UserId;
        var deck = duel.A.DeckId;
        for (var i = 0; i < 15; i++) Assert.True(await decks.AddCopyAsync(owner, deck, card.Id, extra: true));
        Assert.False(await decks.AddCopyAsync(owner, deck, card.Id, extra: true));
        for (var i = 0; i < 3; i++) Assert.True(await decks.AddCopyAsync(owner, deck, card.Id));
        Assert.False(await decks.AddCopyAsync(owner, deck, card.Id));
        await Assert.ThrowsAsync<DeckUnavailableException>(() => decks.RemoveCopyAsync(duel.B.UserId, deck, card.Id, extra: true));
        await decks.RemoveCopyAsync(owner, deck, card.Id, extra: true);
        var summary = Assert.Single(await decks.ListSummariesAsync(owner, Stop));
        Assert.Equal(9, summary.CardCount);
        Assert.Equal(14, summary.ExtraCardCount);
        var entries = await db.DeckCards.AsNoTracking().Where(entry => entry.DeckId == deck && entry.CardId == card.Id).ToListAsync(Stop);
        Assert.Equal(3, Assert.Single(entries, entry => !entry.IsExtra).Count);
        Assert.Equal(14, Assert.Single(entries, entry => entry.IsExtra).Count);
    }

    [Fact]
    public async Task ExtraCardsStayPrivateAndSeparateFromDrawsAndActionsRecheckPermission()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(false);
        await using var scope = duel.Host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var decks = scope.ServiceProvider.GetRequiredService<IDeckService>();
        var secret = new Card { Name = "Unique private extra fixture", Description = "Only within a permitted view", Type = ECardType.Spell };
        db.Cards.Add(secret);
        await db.SaveChangesAsync(Stop);
        Assert.True(await decks.AddCopyAsync(duel.B.UserId, duel.B.DeckId, secret.Id, extra: true));
        Assert.True(await decks.AddCopyAsync(duel.B.UserId, duel.B.DeckId, secret.Id, extra: true));
        foreach (var client in new[] { duel.A, duel.B })
        {
            await Act(client, new(DuelAction.SelectDeck, Reference: client.DeckId));
            await Act(client, new(DuelAction.Ready));
        }
        var initial = await duel.A.Sync();
        Assert.Equal(2, initial.Opponent!.ExtraDeckCount);
        Assert.Empty(initial.Opponent.ExtraDeck);
        Assert.DoesNotContain(secret.Name, await duel.A.PayloadAt(initial.Revision));
        var extra = (await duel.B.Sync()).Self.ExtraDeck;
        Assert.All(extra, card => Assert.Equal(secret.Name, card.Details!.Name));
        await decks.RemoveCopyAsync(duel.B.UserId, duel.B.DeckId, secret.Id, extra: true);
        await Act(duel.B, new(DuelAction.Shuffle));
        await Act(duel.B, new(DuelAction.Draw, Quantity: 6));
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Draw))).Status);
        var owner = await duel.B.Sync();
        Assert.Equal(extra, owner.Self.ExtraDeck);
        Assert.All(owner.Self.Hand, card => Assert.NotEqual(secret.Name, card.Details!.Name));

        var inspect = new DuelCommand(DuelAction.View, Target: owner.Self.Seat, Zone: ZoneType.ExtraDeck);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(inspect)).Status);
        await Act(duel.B, new(DuelAction.Decline, Reference: await Pending(duel.B)));
        Assert.Empty((await duel.A.Sync()).Opponent!.ExtraDeck);
        await AuthorizeView(duel.A);
        var visible = await duel.A.WaitForView(view => view.Opponent?.ExtraDeck.Length == 2);
        Assert.All(visible.Opponent!.ExtraDeck, card => Assert.Equal(secret.Name, card.Details!.Name));
        Assert.DoesNotContain(visible.Opponent.ExtraDeck, card => extra.Any(own => own.Reference == card.Reference));
        var move = new DuelCommand(DuelAction.Move, Reference: visible.Opponent.ExtraDeck[0].Reference, Zone: ZoneType.Hand);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(move)).Status);
        var pending = await Pending(duel.B);
        await Act(duel.B, new(DuelAction.EndView, Reference: Assert.Single(visible.Views).Id));
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: pending))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(move)).Status);

        var requester = await duel.Reconnect(duel.A);
        Assert.Empty((await requester.Sync()).Opponent!.ExtraDeck);
        await AuthorizeView(requester);
        var seen = (await requester.Sync()).Opponent!.ExtraDeck;
        Assert.Equal(DuelStatus.Pending, (await requester.Act(move with { Reference = seen[0].Reference })).Status);
        await Act(duel.B, new(DuelAction.Approve, Reference: await Pending(duel.B)));
        var taken = await requester.Sync();
        Assert.Equal(1, taken.Opponent!.ExtraDeckCount);
        Assert.Empty(taken.Opponent.ExtraDeck);
        Assert.Null(Assert.Single((await duel.B.Sync()).Opponent!.Hand).Details);
        await Act(requester, new(DuelAction.Move, Reference: Assert.Single(taken.Self.Hand).Reference, Zone: ZoneType.ExtraDeck));
        await Act(requester, new(DuelAction.Move, Reference: Assert.Single((await requester.Sync()).Self.ExtraDeck).Reference,
            Zone: ZoneType.FieldMonster, Enabled: true, Defense: true));
        var final = await requester.Sync();
        Assert.Equal(secret.Name, final.Self.Monsters[0]!.Details!.Name);
        Assert.Equal(final.Log, (await duel.B.Sync()).Log);
        Assert.Contains(final.Log, item => item.Text?.Summary?.DestinationZone == ZoneType.ExtraDeck);
        Assert.DoesNotContain(final.Log, item => item.Message.Contains(secret.Name, StringComparison.Ordinal));

        async Task AuthorizeView(DuelTestClient client)
        {
            Assert.Equal(DuelStatus.Pending, (await client.Act(inspect)).Status);
            await Act(duel.B, new(DuelAction.Approve, Reference: await Pending(duel.B)));
        }
    }

    private static async Task Act(DuelTestClient client, DuelCommand command) =>
        Assert.Equal(DuelStatus.Applied, (await client.Act(command)).Status);

    private static async Task<Guid> Pending(DuelTestClient client) =>
        Assert.Single((await client.Sync()).Requests, item => item.Status == PermissionStatus.Pending).Id;
}
