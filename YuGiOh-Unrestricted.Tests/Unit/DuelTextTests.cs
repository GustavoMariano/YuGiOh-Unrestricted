using System.Text.Json;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Localization;

namespace YuGiOh_Unrestricted.Tests.Unit;

public sealed class DuelTextTests
{
    private static readonly UiText Portuguese = UiText.In("pt-BR");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(1, "1 card", "1 carta")]
    [InlineData(2, "2 cards", "2 cartas")]
    public void ViewsAndRequestsFormatCountAndLeavePlayerNamesAlone(int count, string english, string portuguese)
    {
        const string actor = "Álex {0}";
        const string owner = "Bia #";
        var summary = new DuelSummaryText(owner) { Count = count, Zone = ZoneType.Hand };
        var request = new PermissionView(Guid.Empty, 1, 2, DuelAction.View, $"view {count} card(s) in {owner}'s hand", PermissionStatus.Pending)
            { SummaryText = summary };
        var shared = new SharedView(Guid.Empty, 1, 2, request.Summary, null) { SummaryText = summary };
        var entry = Entry($"Opened a shared view of {count} card(s) in hand.",
            new(DuelLogTextId.SharedViewOpened) { Count = count, Zone = ZoneType.Hand });

        Assert.Equal(new DuelDisplayText($"{actor} requested to view {english} in {owner}'s hand.", "en"),
            DuelText.Permission(UiText.English, actor, request));
        Assert.Equal(new DuelDisplayText($"{actor} pediu autorização para ver {portuguese} na mão de {owner}.", "pt-BR"),
            DuelText.Permission(Portuguese, actor, request));
        Assert.Equal($"{actor} pode ver {portuguese} na mão de {owner}.", DuelText.SharedView(Portuguese, actor, shared).Value);
        Assert.Equal($"{actor} can view {english} in {owner}'s hand.", DuelText.SharedView(UiText.English, actor, shared).Value);
        Assert.Equal($"Opened a shared view of {english} in the hand.", DuelText.Log(UiText.English, entry).Value);
        Assert.Equal($"Abriu uma visualização compartilhada de {portuguese} na mão.", DuelText.Log(Portuguese, entry).Value);
    }

    [Fact]
    public void FormatterCoversEveryLogIdentifierInBothCultures()
    {
        foreach (var id in Enum.GetValues<DuelLogTextId>())
        {
            var data = new DuelLogText(id)
            {
                LifeBefore = 8000, LifeAfter = 7900, Roll = 3, Count = 2, Zone = ZoneType.FieldSpellTrap,
                Action = DuelAction.Move, FaceDown = false,
                TurnNumber = 2,
                AttackerSlot = 0, TargetSlot = 2, TargetPlayer = "Sam",
                Summary = new("Yuki") { Zone = ZoneType.Hand, DestinationPlayer = "Sam", DestinationZone = ZoneType.Graveyard }
            };
            var entry = Entry("fallback", data);
            foreach (var culture in new[] { UiText.English, Portuguese })
            {
                var displayed = DuelText.Log(culture, entry);
                Assert.Equal(culture.Language, displayed.Language);
                Assert.NotEqual("fallback", displayed.Value);
                Assert.DoesNotContain("{0}", displayed.Value);
            }
        }

        var placed = Entry("legacy", new(DuelLogTextId.ActionCompleted)
        {
            Action = DuelAction.Move, FaceDown = true,
            Summary = new("Zé {1}") { Zone = ZoneType.Hand, DestinationPlayer = "Lu", DestinationZone = ZoneType.FieldMonster }
        });
        Assert.Equal("Concluiu a ação de mover uma carta da mão de Zé {1} para o campo de monstros de Lu (virada para baixo).",
            DuelText.Log(Portuguese, placed).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(999)]
    [InlineData((int)DuelLogTextId.LifeChanged)]
    public void MissingUnknownOrIncompleteMetadataUsesEnglishFallback(int? id)
    {
        var entry = Entry("Legacy English.", id is { } value ? new DuelLogText((DuelLogTextId)value) : null);
        Assert.Equal(new DuelDisplayText(entry.Message, "en"), DuelText.Log(Portuguese, entry));
        var request = new PermissionView(Guid.Empty, 1, 2, DuelAction.View, "old request", PermissionStatus.Pending)
            { SummaryText = new("Bia") { Count = 2, Zone = (ZoneType)99 } };
        var shared = new SharedView(Guid.Empty, 1, 2, "old view", null);
        Assert.Equal(new DuelDisplayText("Álex requested to old request.", "en"), DuelText.Permission(Portuguese, "Álex", request));
        Assert.Equal(new DuelDisplayText("Álex can old view.", "en"), DuelText.SharedView(Portuguese, "Álex", shared));
    }

    [Fact]
    public void LegacyJsonAndCurrentJsonRetainEnglishAndEventIdentity()
    {
        var legacy = new LegacyEntry(9, DateTimeOffset.UnixEpoch, 1, "Álex", "Dice: 3.");
        var oldJson = JsonSerializer.Serialize(legacy, Json);
        var oldEntry = JsonSerializer.Deserialize<DuelLogEntry>(oldJson, Json)!;
        Assert.Null(oldEntry.Text);
        Assert.Equal(oldJson, JsonSerializer.Serialize(oldEntry, Json));

        var modern = oldEntry with { Text = new(DuelLogTextId.DiceRolled) { Roll = 3 } };
        var newJson = JsonSerializer.Serialize(modern, Json);
        Assert.Equal(legacy, JsonSerializer.Deserialize<LegacyEntry>(newJson, Json));
        Assert.Equal(modern, JsonSerializer.Deserialize<DuelLogEntry>(newJson, Json));
        using var packet = JsonDocument.Parse(newJson);
        var metadata = packet.RootElement.GetProperty("text");
        Assert.Equal(6, metadata.GetProperty("id").GetInt32());
        Assert.Equal(3, metadata.GetProperty("roll").GetInt32());
        Assert.Equal(2, metadata.EnumerateObject().Count());
        Assert.Equal("Dado: 3.", DuelText.Log(Portuguese, modern).Value);

        var oldRequest = JsonSerializer.Deserialize<PermissionView>("""{"summary":"legacy request"}""", Json)!;
        var oldView = JsonSerializer.Deserialize<SharedView>("""{"summary":"legacy view","cards":null}""", Json)!;
        Assert.Null(oldRequest.SummaryText);
        Assert.Null(oldView.SummaryText);
    }

    private static DuelLogEntry Entry(string fallback, DuelLogText? text) =>
        new(1, DateTimeOffset.UnixEpoch, 1, "Álex", fallback) { Text = text };

    private sealed record LegacyEntry(long Number, DateTimeOffset Time, int Seat, string Name, string Message);
}
