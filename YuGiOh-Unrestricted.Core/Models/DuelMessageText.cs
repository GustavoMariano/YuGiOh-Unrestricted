using System.Text.Json.Serialization;

namespace YuGiOh_Unrestricted.Core.Models;

// Numeric identifiers on the wire. Values must remain stable across releases.
public enum DuelLogTextId
{
    Started = 1,
    Ended = 2,
    LifeChanged = 3,
    CoinHeads = 4,
    CoinTails = 5,
    DiceRolled = 6,
    ConsentEnabled = 7,
    ConsentDisabled = 8,
    ConsentEndedOnDisconnect = 9,
    PermissionRequested = 10,
    PermissionApproved = 11,
    PermissionDeclined = 12,
    PermissionCanceled = 13,
    PermissionClosed = 14,
    PermissionStale = 15,
    SharedViewOpened = 16,
    SharedViewEnded = 17,
    SharedViewChanged = 18,
    ActionCompleted = 19,
    TurnStarted = 20,
    AttackDeclared = 21
}

// Describes only facts already present in the public English action summary.
public sealed record DuelSummaryText(string Player)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZoneType? Zone { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DestinationPlayer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZoneType? DestinationZone { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Count { get; init; }
}

public sealed record DuelLogText(DuelLogTextId Id)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AttackerSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TargetSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TurnNumber { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetPlayer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LifeBefore { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LifeAfter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Roll { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Count { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZoneType? Zone { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelAction? Action { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelSummaryText? Summary { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? FaceDown { get; init; }
}
