using System.Text.Json.Serialization;
using YuGiOh_Unrestricted.Core.Models.Enums;

namespace YuGiOh_Unrestricted.Core.Models;

public enum DuelAction
{
    None, SelectDeck, Ready, Draw, Shuffle, Move, Flip, Position, Reveal, View,
    SetPermission, Approve, Decline, Cancel, EndView, Life, Coin, Dice, EndDuel, EndTurn, Attack
}

public enum DuelStatus { Applied, Pending, Rejected, OutOfSequence }
public enum PermissionStatus { Pending, Approved, Declined, Canceled, Stale }
public enum DuelPresence { Disconnected, Reconnecting, Connected }

public sealed record DuelCommand(
    DuelAction Action, long Sequence = 0, int Target = 0, Guid Reference = default,
    ZoneType Zone = default, int Slot = 0, DeckPosition DeckPosition = default,
    bool Enabled = false, bool Defense = false, int Delta = 0, Guid[]? Selection = null, int Quantity = 1,
    long TurnNumber = 0, Guid? AttackTarget = null);

public sealed record DuelResult(DuelStatus Status, long NextSequence, string Message);
public sealed record DuelReceipt(long Sequence, DuelStatus Status, string Message);

public sealed record CardDetails(string Name, string Description, string ImageUrl, int? Attack, int? Defense, int? Level)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ECardType? Type { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Race { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Attribute { get; init; }
    public string? NamePt { get; init; }
    public string? DescriptionPt { get; init; }
    public bool HasEffect { get; init; }
}
public sealed record DuelCardView(Guid Reference, bool FaceDown, bool Defense, bool Published, CardDetails? Details);
public sealed record DuelPlayerView(int Seat, string Name, bool Online, int Life, bool Ready, bool AllowOpponent,
    DuelCardView[] Hand, DuelCardView[] Deck, DuelCardView[] Graveyard, DuelCardView?[] Monsters,
    DuelCardView?[] Spells, DuelCardView? Field, DuelPresence Presence = DuelPresence.Disconnected)
{
    public DuelCardView[] Banished { get; init; } = [];
    public DuelCardView[] ExtraDeck { get; init; } = [];
    public int ExtraDeckCount { get; init; }
}
public sealed record PermissionView(Guid Id, int RequestedBy, int Affected, DuelAction Action, string Summary, PermissionStatus Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelSummaryText? SummaryText { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? SelectedCardNames { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string?[]? SelectedCardNamesPt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelPlacement? Placement { get; init; }
}
public sealed record DuelPlacement(int Slot, bool FaceDown, bool Defense, DeckPosition DeckPosition);
public sealed record SharedView(Guid Id, int RequestedBy, int Affected, string Summary, CardDetails[]? Cards)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelSummaryText? SummaryText { get; init; }
}
public sealed record DuelLogEntry(long Number, DateTimeOffset Time, int Seat, string Name, string Message)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DuelLogText? Text { get; init; }
}
public sealed record DuelLogRange(string Code, long Generation, long Through, DuelLogEntry[] Entries);
public sealed record DuelChatMessage(long Number, int Seat, string Sender, string Text, DateTimeOffset Time)
{
    public const int MaxLength = 500;
}
public sealed record DuelAttack(int AttackerSeat, int AttackerSlot, int TargetSeat, int? TargetSlot, DateTimeOffset ExpiresAt);
public sealed record DuelView(string Code, long Revision, long NextSequence, bool Started, bool Finished,
    DuelPlayerView Self, DuelPlayerView? Opponent, string Coin, int? Dice,
    PermissionView[] Requests, SharedView[] Views, DuelLogEntry[] Log, long Generation = 0, DuelReceipt? LastCommand = null,
    long LogThrough = 0)
{
    public int TurnSeat { get; init; }
    public long TurnNumber { get; init; }
    public DuelAttack[] Attacks { get; init; } = [];
    public DuelChatMessage[] Chat { get; init; } = [];
}
