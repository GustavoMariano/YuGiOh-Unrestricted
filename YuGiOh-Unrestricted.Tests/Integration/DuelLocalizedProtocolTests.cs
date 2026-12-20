using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Tests.Integration;

public sealed class DuelLocalizedProtocolTests
{
    [Fact]
    public async Task PublicMessageParametersAndHistoryAreSharedWithoutDisclosingPrivateCards()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize();
        var baseline = await duel.A.Sync();
        var opponent = baseline.Opponent!;
        var selection = opponent.Deck.Take(2).Select(card => card.Reference).ToArray();

        Assert.Equal(DuelStatus.Pending, (await duel.A.Act(new(DuelAction.View, Target: opponent.Seat,
            Zone: ZoneType.Deck, Selection: selection))).Status);
        var pending = await duel.B.Sync();
        var request = Assert.Single(pending.Requests);
        var publicSummary = new DuelSummaryText(opponent.Name) { Zone = ZoneType.Deck, Count = 2 };
        Assert.Equal(publicSummary, request.SummaryText);
        var requested = Assert.Single(pending.Log, entry => entry.Text?.Id == DuelLogTextId.PermissionRequested);
        Assert.Equal(new DuelLogText(DuelLogTextId.PermissionRequested) { Action = DuelAction.View, Summary = publicSummary },
            requested.Text);

        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Approve, Reference: request.Id))).Status);
        var requester = await duel.A.Sync();
        var recipient = await duel.B.Sync();
        var requesterView = Assert.Single(requester.Views);
        var recipientView = Assert.Single(recipient.Views);
        Assert.Equal(publicSummary, requesterView.SummaryText);
        Assert.Equal(requesterView.SummaryText, recipientView.SummaryText);
        Assert.Null(recipientView.Cards);
        var authorizedCards = Assert.IsType<CardDetails[]>(requesterView.Cards);
        Assert.Equal(2, authorizedCards.Length);
        Assert.Equal(requester.Log, recipient.Log);

        using var recipientJson = JsonDocument.Parse(await duel.B.PayloadAt(recipient.Revision));
        var sharedPayload = recipientJson.RootElement.GetProperty("views")[0];
        Assert.Equal(JsonValueKind.Null, sharedPayload.GetProperty("cards").ValueKind);
        var summaryPayload = sharedPayload.GetProperty("summaryText");
        Assert.Equal(new[] { "count", "player", "zone" }, summaryPayload.EnumerateObject().Select(p => p.Name).Order());
        var publicLog = recipientJson.RootElement.GetProperty("log").GetRawText();
        foreach (var card in authorizedCards)
        {
            Assert.DoesNotContain(card.Name, publicLog);
            Assert.DoesNotContain(card.Description, publicLog);
            Assert.DoesNotContain(card.Name, sharedPayload.GetRawText());
        }
        Assert.All(selection, reference => Assert.DoesNotContain(reference.ToString(), publicLog, StringComparison.OrdinalIgnoreCase));

        var resumed = await duel.Reconnect(duel.A);
        var state = await resumed.Sync();
        Assert.Empty(state.Views);
        var recovered = await resumed.Connection.InvokeAsync<DuelLogRange>("ReadLog", 0L, TestContext.Current.CancellationToken);
        Assert.Equal(state.Log.Length, recovered.Through);
        Assert.Equal(state.Log, recovered.Entries);
        Assert.Equal(requester.Log, recovered.Entries.Take(requester.Log.Length));
        Assert.Equal(Enumerable.Range(1, recovered.Entries.Length).Select(number => (long)number),
            recovered.Entries.Select(entry => entry.Number));
        Assert.Equal(recovered.Entries, (await duel.B.Sync()).Log);
    }
}
