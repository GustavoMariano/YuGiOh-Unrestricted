using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DuelPrivacyTests
{
    [Fact]
    public async Task ASelectedHandCardIsVisibleOnlyToTheRequesterUntilTheViewEnds()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw, Quantity: 3))).Status);
        var initial = await duel.A.Sync();
        var hand = initial.Opponent!.Hand;
        var reference = hand[1].Reference;
        var view = new DuelCommand(DuelAction.View, Target: initial.Opponent.Seat, Zone: ZoneType.Hand, Selection: [reference]);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(view)).Status);
        var first = Assert.Single((await duel.B.Sync()).Requests);
        Assert.Equal(hand, (await duel.A.Sync()).Opponent!.Hand);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Decline, Reference: first.Id))).Status);
        Assert.Equal(hand, (await duel.A.Sync()).Opponent!.Hand);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(view)).Status);
        var request = Assert.Single((await duel.B.Sync()).Requests, item => item.Status == PermissionStatus.Pending);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: request.Id))).Status);
        var pushed = await duel.A.WaitForView(snapshot => snapshot.Views.Any());
        var allowed = Assert.Single(pushed.Views);
        var card = Assert.Single(pushed.Opponent!.Hand, item => item.Details is not null);
        Assert.Equal(reference, card.Reference);
        Assert.Equal(Assert.Single(allowed.Cards!), card.Details);
        Assert.False(card.FaceDown);
        Assert.False(card.Published);
        Assert.Equal(hand.Select(item => item.Reference), pushed.Opponent.Hand.Select(item => item.Reference));
        Assert.Equal(pushed.Opponent.Hand, (await duel.A.Sync()).Opponent!.Hand);
        var owner = await duel.B.Sync();
        Assert.Null(Assert.Single(owner.Views).Cards);
        Assert.All(owner.Self.Hand, item => Assert.False(item.Published));
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.EndView, Reference: allowed.Id))).Status);
        var closed = await duel.A.WaitForView(snapshot => snapshot.Revision > pushed.Revision && snapshot.Views.Length == 0);
        Assert.Equal(hand, closed.Opponent!.Hand);
    }

    [Fact]
    public async Task ImportedMetadataIsFrozenAndOnlyDisclosedToAuthorizedPlayers()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false);
        await using var scope = duel.Host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var stop = TestContext.Current.CancellationToken;
        var cards = db.Cards.Where(card => card.Name.StartsWith("Beta-hidden"));
        await cards.ExecuteUpdateAsync(change => change.SetProperty(card => card.Race, "Private race")
            .SetProperty(card => card.Attribute, "DIVINE").SetProperty(card => card.Attack, -1)
            .SetProperty(card => card.NamePt, "Nome privado").SetProperty(card => card.DescriptionPt, "Descrição antiga")
            .SetProperty(card => card.HasEffect, true), stop);
        foreach (var client in new[] { duel.A, duel.B })
        {
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.SelectDeck, Reference: client.DeckId))).Status);
            Assert.Equal(DuelStatus.Applied, (await client.Act(new(DuelAction.Ready))).Status);
        }
        await cards.ExecuteUpdateAsync(change => change.SetProperty(card => card.Race, "Catalog edit")
            .SetProperty(card => card.DescriptionPt, "Descrição atualizada"), stop);
        var initial = await duel.A.Sync();
        var hidden = await duel.A.PayloadAt(initial.Revision);
        Assert.DoesNotContain("Private race", hidden);
        Assert.DoesNotContain("DIVINE", hidden);
        Assert.DoesNotContain("Nome privado", hidden);
        Assert.All((await duel.B.Sync()).Self.Deck, card =>
        {
            Assert.Equal("Private race", card.Details?.Race);
            Assert.Equal(-1, card.Details?.Attack);
        });
        var target = initial.Opponent!;
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(new(DuelAction.View, Target: target.Seat,
            Zone: ZoneType.Deck, Selection: [target.Deck[0].Reference]))).Status);
        var request = Assert.Single((await duel.B.Sync()).Requests);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: request.Id))).Status);
        var detail = Assert.Single(Assert.Single((await duel.A.Sync()).Views).Cards!);
        Assert.Equal("Private race", detail.Race);
        Assert.Equal("DIVINE", detail.Attribute);
        Assert.Equal(-1, detail.Attack);
        Assert.True(detail.HasEffect);
        Assert.Equal("Nome privado", detail.NamePt);
        Assert.Equal("Descrição antiga", detail.DescriptionPt);
    }

    [Fact]
    public async Task SnapshotsAndResyncContainOnlyPublicFieldsAndUnorderedOpaqueSelectors()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var initial = await duel.A.Sync();
        var payload = await duel.A.PayloadAt(initial.Revision);
        Assert.DoesNotContain("Beta-hidden", payload);
        Assert.DoesNotContain("Beta-private-description", payload);
        Assert.DoesNotContain("Beta-image", payload);
        Assert.DoesNotContain("libraryCardId", payload, StringComparison.OrdinalIgnoreCase);
        var hiddenDeck = initial.Opponent!.Deck;
        Assert.Equal(6, hiddenDeck.Length);
        Assert.Equal(hiddenDeck.Select(card => card.Reference).Order(), hiddenDeck.Select(card => card.Reference));
        var actualDeckReferences = (await duel.B.Sync()).Self.Deck.Select(card => card.Reference);
        Assert.Empty(hiddenDeck.Select(card => card.Reference).Intersect(actualDeckReferences));

        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Draw))).Status);
        var ownedCard = Assert.Single((await duel.B.Sync()).Self.Hand);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Move, Reference: ownedCard.Reference, Zone: ZoneType.FieldMonster, Enabled: true, Defense: true))).Status);
        var field = Assert.Single((await duel.A.Sync()).Opponent!.Monsters.OfType<DuelCardView>());
        Assert.Null(field.Details);
        var latest = await duel.A.Sync();
        Assert.DoesNotContain(ownedCard.Details!.Name, await duel.A.PayloadAt(latest.Revision));
        var bField = Assert.Single((await duel.B.Sync()).Self.Monsters.OfType<DuelCardView>());
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Flip, Reference: bField.Reference, Enabled: false))).Status);
        var visible = Assert.Single((await duel.A.Sync()).Opponent!.Monsters.OfType<DuelCardView>());
        Assert.Equal(ownedCard.Details.Name, visible.Details?.Name);

        bField = Assert.Single((await duel.B.Sync()).Self.Monsters.OfType<DuelCardView>());
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Flip, Reference: bField.Reference, Enabled: true))).Status);
        var rejoined = await duel.Reconnect(duel.A);
        var synced = await rejoined.Sync();
        Assert.DoesNotContain("Beta-hidden", await rejoined.PayloadAt(synced.Revision));
        var coveredCard = Assert.Single(synced.Opponent!.Monsters.OfType<DuelCardView>());
        Assert.Null(coveredCard.Details);
        Assert.NotEqual(visible.Reference, coveredCard.Reference);
        Assert.DoesNotContain("Beta-hidden", JsonSerializer.Serialize(synced.Log));
        Assert.Equal((await duel.B.Sync()).Log, synced.Log);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task SelectedViewDisclosesExactlyTheAuthorizedCardsAndEitherSideCanEndIt(int amount, bool affectedEnds)
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var initial = await duel.A.Sync();
        var zone = initial.Opponent!.Deck;
        Assert.All(zone, card => Assert.Null(card.Details));
        var selected = zone.Take(amount).Select(card => card.Reference).ToArray();
        var command = new DuelCommand(DuelAction.View, Target: initial.Opponent.Seat, Zone: ZoneType.Deck, Selection: selected);
        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(command)).Status);
        var pending = await duel.B.Sync();
        var request = Assert.Single(pending.Requests);
        Assert.Empty((await duel.A.Sync()).Views);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: request.Id))).Status);
        var allowed = await duel.A.Sync();
        var shared = Assert.Single(allowed.Views);
        Assert.Equal(amount, shared.Cards!.Length);
        Assert.Equal(amount, shared.Cards.Select(card => card.Name).Distinct().Count());
        Assert.All(allowed.Opponent!.Deck, card => Assert.Null(card.Details));
        Assert.Null(Assert.Single((await duel.B.Sync()).Views).Cards);
        using var json = JsonDocument.Parse(await duel.A.PayloadAt(allowed.Revision));
        Assert.Equal(amount, json.RootElement.GetProperty("views")[0].GetProperty("cards").GetArrayLength());
        var owner = affectedEnds ? duel.B : duel.A;
        Assert.Equal(DuelStatus.Applied, (await owner.Act(new(DuelAction.EndView, Reference: shared.Id))).Status);
        var closed = await duel.A.Sync();
        Assert.Empty(closed.Views);
        Assert.Empty((await duel.B.Sync()).Views);
        Assert.DoesNotContain("Beta-hidden", await duel.A.PayloadAt(closed.Revision));
        Assert.Equal(DuelStatus.Rejected, (await owner.Act(new(DuelAction.EndView, Reference: shared.Id))).Status);
        Assert.Equal(DuelStatus.Rejected, (await duel.B.Act(new(DuelAction.Approve, Reference: request.Id))).Status);
    }

    [Fact]
    public async Task WholeZoneConsentDoesNotIncludeNewCardsOrSurviveAReconnect()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var enemy = (await duel.A.Sync()).Opponent!;
        await duel.B.Act(new(DuelAction.Draw));
        await duel.B.Act(new(DuelAction.SetPermission, Enabled: true));
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.View, Target: enemy.Seat, Zone: ZoneType.Hand))).Status);
        var initial = Assert.Single((await duel.A.Sync()).Views);
        Assert.Single(initial.Cards!);
        await duel.B.Act(new(DuelAction.Draw));
        Assert.Single(Assert.Single((await duel.A.Sync()).Views).Cards!);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.View, Target: enemy.Seat, Zone: ZoneType.Deck))).Status);
        Assert.Contains((await duel.A.Sync()).Views, shared => shared.Cards?.Length == 4);
        var rejoined = await duel.Reconnect(duel.A);
        var restored = await rejoined.Sync();
        Assert.Empty(restored.Views);
        Assert.DoesNotContain("Beta-hidden", await rejoined.PayloadAt(restored.Revision));
        Assert.Equal((await duel.B.Sync()).Log, restored.Log);
        Assert.Equal(Enumerable.Range(1, restored.Log.Length).Select(i => (long)i), restored.Log.Select(entry => entry.Number));
        Assert.Empty((await duel.B.Sync()).Views);
    }

    [Fact]
    public async Task LogIsSharedOrderedIdempotentAndExcludesPrivateConsultation()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var baseline = await duel.A.Sync();
        Assert.Equal(baseline.Log, (await duel.A.Sync()).Log);
        var coin = new DuelCommand(DuelAction.Coin, Sequence: baseline.NextSequence);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Send(coin)).Status);
        Assert.Equal(DuelStatus.OutOfSequence, (await duel.A.Send(coin)).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Dice))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Life, Delta: -1500))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Life, Target: baseline.Self.Seat, Delta: -700))).Status);
        var next = await duel.B.Sync();
        Assert.Equal(baseline.Log.Length + 4, next.Log.Length);
        Assert.Single(next.Log, item => item.Message.Contains("8000 to 6500", StringComparison.Ordinal));
        Assert.Equal(5800, next.Opponent!.Life);
        Assert.Equal((await duel.A.Sync()).Log, next.Log);
        Assert.All(next.Log, entry => Assert.NotEqual(default, entry.Time));
    }

    [Fact]
    public async Task EndingTheDuelClosesPermissionsAndPreventsFurtherMutations()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var seats = await duel.B.Sync();
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.View, Target: seats.Self.Seat, Zone: ZoneType.Deck))).Status);
        Assert.Equal(DuelStatus.Pending, (await duel.B.Act(new(DuelAction.View, Target: seats.Opponent!.Seat, Zone: ZoneType.Deck))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.EndDuel))).Status);
        var ended = await duel.A.Sync();
        Assert.True(ended.Finished);
        Assert.Empty(ended.Views);
        Assert.DoesNotContain(ended.Requests, request => request.Status == PermissionStatus.Pending);
        Assert.False(ended.Opponent!.AllowOpponent);
        Assert.Equal(DuelStatus.Rejected, (await duel.A.Act(new(DuelAction.Draw))).Status);
        Assert.Equal(ended.Log, (await duel.B.Sync()).Log);
    }
}
