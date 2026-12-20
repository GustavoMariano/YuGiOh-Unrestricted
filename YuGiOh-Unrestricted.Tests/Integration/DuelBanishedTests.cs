using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelBanishedTests
{
    [Fact]
    public async Task OnlyGraveyardCardsCanBeBanishedAndRemainPublicAndReadOnlyAfterReconnect()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Draw))).Status);
        var card = Assert.Single((await duel.A.Sync()).Self.Hand);
        var banish = new DuelCommand(DuelAction.Move, Reference: card.Reference, Zone: ZoneType.Banished);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(banish with { Enabled = true })).Status);
        Assert.Equal(card, Assert.Single((await duel.A.Sync()).Self.Hand));
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(banish)).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(banish with { Zone = ZoneType.Graveyard })).Status);
        var buried = Assert.Single((await duel.B.Sync()).Opponent!.Graveyard);
        Assert.Equal(card.Details, buried.Details);
        Assert.False(buried.FaceDown);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(banish with { Reference = buried.Reference })).Status);
        var state = await duel.A.Sync();
        var publicCard = Assert.Single(state.Self.Banished);
        Assert.NotEqual(card.Reference, publicCard.Reference);
        Assert.Equal(card.Details, publicCard.Details);
        Assert.True(publicCard.Published);
        Assert.False(publicCard.FaceDown);
        Assert.Empty(state.Self.Graveyard);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Flip, Reference: publicCard.Reference, Enabled: true))).Status);
        var rejoined = await duel.Reconnect(duel.B);
        Assert.Equal(publicCard, Assert.Single((await rejoined.Sync()).Opponent!.Banished));

        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        foreach (var zone in Enum.GetValues<ZoneType>())
            Assert.Equal(DuelStatus.Rejected, (await rejoined.Act(new(DuelAction.Move, Reference: publicCard.Reference, Zone: zone))).Status);
        Assert.Equal(DuelStatus.Rejected, (await rejoined.Act(new(DuelAction.Position, Reference: publicCard.Reference, Enabled: true))).Status);
        Assert.Equal(DuelStatus.Rejected, (await rejoined.Act(new(DuelAction.Reveal, Reference: publicCard.Reference))).Status);
        Assert.Equal(publicCard, Assert.Single((await rejoined.Sync()).Opponent!.Banished));
    }

    [Fact]
    public async Task BanishGroupWaitsForPermissionAndRevalidatesAllReferencesBeforePublishing()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw, Quantity: 3))).Status);
        var observed = (await duel.A.Sync()).Opponent!.Hand;
        var group = new DuelCommand(DuelAction.Move, Zone: ZoneType.Banished,
            Selection: observed.Take(2).Select(item => item.Reference).ToArray());
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(group with { Selection = [observed[0].Reference, Guid.NewGuid()] })).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(group)).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission))).Status);
        var bury = group with { Zone = ZoneType.Graveyard, Selection = observed.Select(card => card.Reference).ToArray() };
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(bury)).Status);
        var waiting = await duel.A.Sync();
        var burial = Assert.Single(waiting.Requests);
        Assert.Empty(waiting.Self.Banished);
        Assert.All(waiting.Opponent!.Hand, card => Assert.Null(card.Details));
        Assert.All(burial.SelectedCardNames!, Assert.Null);
        Assert.DoesNotContain("Beta-hidden", await duel.A.PayloadAt(waiting.Revision));
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: burial.Id))).Status);
        group = group with { Selection = (await duel.A.Sync()).Opponent!.Graveyard.Take(2).Select(card => card.Reference).ToArray() };
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group)).Status);
        var pending = await Pending(duel.B);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Decline, Reference: pending.Id))).Status);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group)).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Cancel, Reference: (await Pending(duel.A)).Id))).Status);

        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group)).Status);
        var stale = await Pending(duel.B);
        var owner = await duel.B.Sync();
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Move, Reference: owner.Self.Graveyard[0].Reference,
            Zone: ZoneType.Hand))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: stale.Id))).Status);
        Assert.Empty((await duel.A.Sync()).Self.Banished);
        var remaining = (await duel.A.Sync()).Opponent!.Graveyard;
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(group with { Selection = remaining.Select(item => item.Reference).ToArray() })).Status);
        var approval = await Pending(duel.B);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: approval.Id))).Status);
        var after = await duel.A.Sync();
        Assert.Empty(after.Self.Banished);
        Assert.Equal(2, after.Opponent!.Banished.Length);
        Assert.Equal(after.Opponent.Banished, (await duel.B.Sync()).Self.Banished);
        var move = Assert.Single(after.Log, entry => entry.Text is { Id: DuelLogTextId.ActionCompleted, Summary.DestinationZone: ZoneType.Banished });
        Assert.Contains("move 2 cards", DuelText.Log(UiText.English, move).Value);
        Assert.Contains("setor de banidas", DuelText.Log(UiText.In("pt-BR"), move).Value);
        Assert.Equal(after.Log, (await duel.B.Sync()).Log);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Move, Reference: after.Opponent.Banished[0].Reference,
            Zone: ZoneType.Hand))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Move, Zone: ZoneType.Deck,
            Selection: after.Opponent.Banished.Select(card => card.Reference).ToArray()))).Status);
        Assert.Equal(after.Opponent.Banished, (await duel.A.Sync()).Opponent!.Banished);
    }

    private static async Task<PermissionView> Pending(DuelTestClient client) =>
        Assert.Single((await client.Sync()).Requests, request => request.Status == PermissionStatus.Pending);
}
