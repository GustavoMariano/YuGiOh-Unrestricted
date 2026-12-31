using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Core.Services;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed class DuelState(string code, TimeProvider clock, Random? random = null)
{
    private enum Phase { Preparing, Active, Finished }

    public SemaphoreSlim Gate { get; } = new(1, 1);
    public List<DuelSeat> Seats { get; } = [];
    public long Revision { get; private set; }
    private readonly List<DuelPermission> _requests = [];
    private readonly Dictionary<Guid, DuelPlan> _views = [];
    private readonly List<DuelLogEntry> _log = [];
    private const int ChatCapacity = 100;
    private readonly Queue<DuelChatMessage> _chat = new();
    private long _chatNumber;
    private readonly List<DuelAttack> _attacks = [];
    private readonly Random _random = random ?? Random.Shared;
    private Phase _phase;
    private DuelSeat? _turnPlayer;
    private long _turnNumber;
    private string _coin = "";
    private int? _dice;

    public MatchRuntimeStatus Status => _phase switch
    {
        Phase.Active => MatchRuntimeStatus.Started,
        Phase.Finished => MatchRuntimeStatus.Finished,
        _ => MatchRuntimeStatus.Waiting
    };

    public bool UpdateRoster(MatchRoster roster)
    {
        if (Seats.Any(s => !roster.Seats.Any(member => member.UserId == s.UserId && member.Number == s.Number))) return false;
        var changed = false;
        foreach (var member in roster.Seats)
        {
            var seat = Seats.Find(s => s.UserId == member.UserId);
            if (seat is null)
            {
                Seats.Add(new DuelSeat(member.Number, member.UserId, member.Nickname));
                changed = true;
            }
            else if (seat.Name != member.Nickname)
            {
                seat.Name = member.Nickname;
                changed = true;
            }
        }
        if (changed) Changed();
        return true;
    }

    public int LogCount => _log.Count;

    public DuelView Project(DuelSeat viewer) => Project(viewer, _log.ToArray());

    public DuelView ProjectUpdate(DuelSeat viewer) => Project(viewer, CopyLog(Math.Max(0, _log.Count - 24), 24));

    public DuelLogRange LogAfter(DuelSeat viewer, int after) => new(code, viewer.Generation, _log.Count, CopyLog(after, 256));

    private DuelLogEntry[] CopyLog(int after, int limit)
    {
        var records = new DuelLogEntry[Math.Min(limit, _log.Count - after)];
        _log.CopyTo(after, records, 0, records.Length);
        return records;
    }

    private DuelView Project(DuelSeat viewer, DuelLogEntry[] log) => new(code, Revision, viewer.NextSequence, _phase != Phase.Preparing, _phase == Phase.Finished,
        viewer.Project(true), ProjectOpponent(viewer), _coin, _dice,
        _requests.Where(r => r.Status == PermissionStatus.Pending).Concat(
            _requests.Where(r => r.Status != PermissionStatus.Pending).TakeLast(12)).Select(r => r.Project(viewer)).ToArray(),
        _views.Select(pair => new SharedView(pair.Key, pair.Value.Actor.Number, pair.Value.Affected.Number,
            pair.Value.Summary, pair.Value.Actor == viewer
                ? pair.Value.Cards.OrderBy(c => c.HiddenReference).Select(c => c.Details).ToArray() : null)
            { SummaryText = pair.Value.SummaryText }).ToArray(),
        log, viewer.Generation, viewer.LastCommand, _log.Count)
        {
            TurnSeat = _turnPlayer?.Number ?? 0, TurnNumber = _turnNumber,
            Attacks = _attacks.FindAll(attack => attack.ExpiresAt > clock.GetUtcNow()).ToArray(),
            Chat = _chat.ToArray()
        };

    public bool SendChat(DuelSeat sender, string? message)
    {
        if (_phase != Phase.Active || message is null || message.Length > DuelChatMessage.MaxLength ||
            string.IsNullOrWhiteSpace(message)) return false;
        if (_chat.Count == ChatCapacity) _chat.Dequeue();
        _chat.Enqueue(new(++_chatNumber, sender.Number, sender.Name, message.Trim(), clock.GetUtcNow()));
        Changed();
        return true;
    }

    private DuelPlayerView? ProjectOpponent(DuelSeat viewer)
    {
        var opponent = Seats.Find(seat => seat != viewer);
        if (opponent is null) return null;
        var authorized = _views.Values.Where(plan => plan.Actor == viewer && plan.Affected == opponent &&
            plan.Source.Type == ZoneType.Hand && plan.Command.Selection is { Length: 1 } && plan.CardsStillPresent)
            .Select(plan => plan.Cards[0]).ToHashSet();
        return opponent.Project(false, authorized, AuthorizedExtra(viewer, opponent));
    }

    private HashSet<DuelCard> AuthorizedExtra(DuelSeat viewer, DuelSeat controller) =>
        _views.Values.Where(plan => plan.Actor == viewer && plan.Affected == controller &&
            plan.Source.Type == ZoneType.ExtraDeck && plan.CardsStillPresent).SelectMany(plan => plan.Cards).ToHashSet();

    private bool HasExtraAccess(DuelPlan plan) =>
        plan.Command.Action != DuelAction.Move || plan.Source.Type != ZoneType.ExtraDeck || plan.Actor == plan.Affected ||
        AuthorizedExtra(plan.Actor, plan.Affected).IsSupersetOf(plan.Cards);

    public void Changed()
    {
        Revision++;
        var recent = _requests.Where(request => request.Status != PermissionStatus.Pending).TakeLast(12).ToHashSet();
        _requests.RemoveAll(request => request.Status != PermissionStatus.Pending && !recent.Contains(request));
    }

    public void Disconnected(DuelSeat seat)
    {
        seat.Connection = null;
        if (_phase == Phase.Preparing) seat.Ready = false;
        if (seat.AllowOpponent)
        {
            seat.AllowOpponent = false;
            Log(seat, "General permission ended on disconnect.", new(DuelLogTextId.ConsentEndedOnDisconnect));
        }
        CloseAccess(seat);
        Changed();
    }

    public bool NeedsDeck(DuelSeat actor, DuelCommand command) => _phase == Phase.Preparing && command.Action == DuelAction.SelectDeck &&
        command.Sequence == actor.NextSequence && DuelCommandRules.IsValid(command);

    public MatchRuntimeStatus? NextStatus(DuelSeat actor, DuelCommand command)
    {
        if (command.Sequence != actor.NextSequence || !DuelCommandRules.IsValid(command)) return null;
        if (_phase == Phase.Active && command.Action == DuelAction.EndDuel) return MatchRuntimeStatus.Finished;
        if (_phase == Phase.Preparing && command.Action == DuelAction.Ready && CanReady(actor) && CanStart(actor))
            return MatchRuntimeStatus.Started;
        return null;
    }

    public DuelResult TransitionFailed(DuelSeat actor, DuelCommand command)
    {
        actor.NextSequence++;
        return Complete(actor, command, Rejected(actor, "The battle state could not be saved. Try again."));
    }

    public DuelResult Execute(DuelSeat actor, DuelCommand command, Deck? selectedDeck = null)
    {
        if (command.Sequence != actor.NextSequence)
            return new(DuelStatus.OutOfSequence, actor.NextSequence, "This command was already handled or is out of date.");
        actor.NextSequence++;
        var result = ExecuteCurrent(actor, command, selectedDeck);
        if (result.Status == DuelStatus.Applied && command.Action is DuelAction.Move or DuelAction.Draw or DuelAction.Shuffle or
            DuelAction.Flip or DuelAction.Position or DuelAction.Reveal or DuelAction.Approve)
        {
            foreach (var request in _requests.Where(item => item.Status == PermissionStatus.Pending && !item.Plan.IsCurrent))
                MarkStale(actor, request);
        }
        return Complete(actor, command, result);
    }

    private DuelResult Complete(DuelSeat actor, DuelCommand command, DuelResult result)
    {
        actor.LastCommand = new DuelReceipt(command.Sequence, result.Status, result.Message);
        Changed();
        return result;
    }

    private DuelResult ExecuteCurrent(DuelSeat actor, DuelCommand command, Deck? selectedDeck)
    {
        if (!DuelCommandRules.IsValid(command)) return Rejected(actor, "That command has invalid values.");
        if (_phase == Phase.Finished) return Rejected(actor, "The duel has ended.");
        if (_phase == Phase.Preparing) return Prepare(actor, command, selectedDeck);
        if (command.Action is DuelAction.SelectDeck or DuelAction.Ready) return Rejected(actor, "The duel has already started.");

        switch (command.Action)
        {
            case DuelAction.Life:
                var affected = command.Target == 0 ? actor : Seats.Find(seat => seat.Number == command.Target);
                if (affected is null) return Rejected(actor);
                var previousLife = affected.Life;
                var life = (long)previousLife + command.Delta;
                if (life is < int.MinValue or > int.MaxValue || command.Delta == 0) return Rejected(actor);
                affected.Life = (int)life;
                Log(actor, $"Changed {affected.Name}'s life points from {previousLife} to {life}.",
                    new(DuelLogTextId.LifeChanged) { TargetPlayer = affected.Name, LifeBefore = previousLife, LifeAfter = affected.Life });
                return Applied(actor);
            case DuelAction.Coin:
                _coin = _random.Next(2) == 0 ? "Heads" : "Tails";
                Log(actor, $"Coin: {_coin}.", new(_coin == "Heads" ? DuelLogTextId.CoinHeads : DuelLogTextId.CoinTails));
                return Applied(actor);
            case DuelAction.Dice:
                _dice = _random.Next(1, 7);
                Log(actor, $"Dice: {_dice}.", new(DuelLogTextId.DiceRolled) { Roll = _dice });
                return Applied(actor);
            case DuelAction.SetPermission:
                if (actor.AllowOpponent == command.Enabled) return Applied(actor);
                actor.AllowOpponent = command.Enabled;
                Log(actor, command.Enabled ? "Enabled general permission for the opponent." : "Disabled general permission for the opponent.",
                    new(command.Enabled ? DuelLogTextId.ConsentEnabled : DuelLogTextId.ConsentDisabled));
                return Applied(actor);
            case DuelAction.Approve or DuelAction.Decline or DuelAction.Cancel:
                return Decide(actor, command);
            case DuelAction.EndView:
                if (!_views.TryGetValue(command.Reference, out var shared) || (actor != shared.Actor && actor != shared.Affected))
                    return Rejected(actor, "This viewing session has ended.");
                _views.Remove(command.Reference);
                Log(actor, "Ended a shared card view.", new(DuelLogTextId.SharedViewEnded));
                return Applied(actor);
            case DuelAction.Attack:
                return DeclareAttack(actor, command);
            case DuelAction.EndTurn:
                if (_turnPlayer != actor || command.TurnNumber != _turnNumber)
                    return Rejected(actor, "You can only end your current turn.");
                StartTurn(Seats.Single(seat => seat != actor));
                return Applied(actor);
            case DuelAction.EndDuel:
                _phase = Phase.Finished;
                _chat.Clear();
                _attacks.Clear();
                foreach (var seat in Seats)
                {
                    seat.AllowOpponent = false;
                    CloseAccess(seat);
                }
                Log(actor, "Ended the duel.", new(DuelLogTextId.Ended));
                return Applied(actor);
        }

        var plan = DuelPlan.Create(Seats, actor, command);
        if (plan is null && command.Action == DuelAction.Draw &&
            Seats.Any(s => (s.Number == command.Target || (command.Target == 0 && s == actor)) && s.Zones[ZoneType.Deck].Cards.Count == 0))
            return Rejected(actor, "That deck is empty.");
        if (plan is null && command.Action == DuelAction.Draw && command.Quantity > 1)
            return Rejected(actor, "There are not enough cards in that deck.");
        if (plan is null || !HasExtraAccess(plan)) return Rejected(actor, "The card, zone or target is unavailable for that action.");
        if (plan.Affected == actor) return Apply(plan) ? Applied(actor) : Rejected(actor);
        if (plan.Affected.Connection is null) return Rejected(actor, "The opponent is disconnected.");
        if (command.Action == DuelAction.View && _views.Values.Any(p => p.Actor == actor && p.SameAction(plan)))
            return Rejected(actor, "That card view is already active.");
        var duplicate = _requests.Find(request => request.Status == PermissionStatus.Pending && request.Plan.Actor == actor &&
            request.Plan.IsCurrent && request.Plan.SameAction(plan));
        if (plan.Affected.AllowOpponent)
        {
            if (!Apply(plan)) return Rejected(actor);
            if (duplicate is not null) duplicate.Status = PermissionStatus.Approved;
            return Applied(actor);
        }

        if (duplicate is not null)
            return new(DuelStatus.Pending, actor.NextSequence, "An identical request is already pending.");
        _requests.Add(new DuelPermission(Guid.NewGuid(), plan));
        Log(actor, $"Requested permission to {plan.Summary}.",
            new(DuelLogTextId.PermissionRequested) { Action = plan.Command.Action, Summary = plan.SummaryText });
        return new(DuelStatus.Pending, actor.NextSequence, "Waiting for the opponent's permission.");
    }

    private DuelResult Prepare(DuelSeat actor, DuelCommand command, Deck? selectedDeck)
    {
        if (command.Action == DuelAction.SelectDeck)
        {
            if (selectedDeck is null || selectedDeck.Id != command.Reference || selectedDeck.UserId != actor.UserId)
                return Rejected(actor, "Choose an available deck you own before starting.");
            var entries = selectedDeck.Cards;
            var total = DeckRules.TotalCards(selectedDeck);
            var extraTotal = DeckRules.TotalCards(selectedDeck, extra: true);
            if (total is < 1 or > DeckRules.MaxCards || entries.Any(entry =>
                    entry.Count < 1 || (!entry.IsExtra && entry.Count > DeckRules.MaxCopiesPerCard) || entry.Card is null ||
                    entry.CardId == Guid.Empty || entry.Card.Id != entry.CardId || entry.DeckId != selectedDeck.Id) ||
                entries.Select(entry => (entry.CardId, entry.IsExtra)).Distinct().Count() != entries.Count)
                return Rejected(actor, "Choose a complete deck with 1–50 cards and at most 3 copies of each card.");
            if (extraTotal > DeckRules.MaxExtraCards)
                return Rejected(actor, "The Extra Deck allows at most 15 cards.");

            var cards = new List<DuelCard?>((int)total);
            var extra = new List<DuelCard?>((int)extraTotal);
            foreach (var entry in entries)
                for (var copy = 0; copy < entry.Count; copy++)
                    (entry.IsExtra ? extra : cards).Add(DuelCard.FromCatalog(entry.Card, actor.Number));
            actor.Zones[ZoneType.Deck].LoadDeck(cards);
            actor.Zones[ZoneType.ExtraDeck].LoadDeck(extra);
            actor.SelectedDeckId = selectedDeck.Id;
            actor.Ready = false;
            return Applied(actor);
        }

        if (command.Action != DuelAction.Ready) return Rejected(actor, "Start the duel first.");
        if (!CanReady(actor)) return Rejected(actor);
        if (CanStart(actor))
        {
            var shuffles = Seats.Select(s => s.Zones[ZoneType.Deck].PrepareShuffle(_random)).ToArray();
            foreach (var shuffle in shuffles) shuffle.Apply();
            actor.Ready = true;
            _phase = Phase.Active;
            Log(actor, "The duel started and both decks were shuffled.", new(DuelLogTextId.Started));
            StartTurn(Seats[_random.Next(Seats.Count)]);
        }
        else actor.Ready = true;
        return Applied(actor);
    }

    private void StartTurn(DuelSeat player)
    {
        _turnPlayer = player;
        _turnNumber++;
        Log(player, $"Started turn {_turnNumber}.", new(DuelLogTextId.TurnStarted) { TurnNumber = _turnNumber });
    }

    private DuelResult DeclareAttack(DuelSeat actor, DuelCommand command)
    {
        if (_turnPlayer != actor || command.TurnNumber != _turnNumber)
            return Rejected(actor, "You can only attack during your current turn.");
        var attackerSlot = FindMonsterSlot(actor, command.Reference, owner: true);
        if (attackerSlot < 0 || actor.Zones[ZoneType.FieldMonster].Cards[attackerSlot] is not
            { FaceDown: false, Defense: false, Details.Type: ECardType.Monster })
            return Rejected(actor, "Choose your own face-up monster in attack position.");

        var opponent = Seats.Single(seat => seat != actor);
        int? targetSlot = null;
        if (command.AttackTarget is { } reference)
        {
            var slot = FindMonsterSlot(opponent, reference, owner: false);
            // A face-down card in a monster slot is eligible without consulting its private type.
            if (slot < 0 || opponent.Zones[ZoneType.FieldMonster].Cards[slot] is
                { FaceDown: false, Details.Type: not ECardType.Monster })
                return Rejected(actor, "That attack target is unavailable.");
            targetSlot = slot;
        }

        var now = clock.GetUtcNow();
        _attacks.RemoveAll(attack => attack.ExpiresAt <= now);
        _attacks.Add(new(actor.Number, attackerSlot, opponent.Number, targetSlot, now.AddSeconds(5)));
        var targetName = targetSlot is { } index ? $"{opponent.Name}'s M{index + 1}" : opponent.Name;
        var action = targetSlot is null ? "a direct attack" : "an attack";
        Log(actor, $"Declared {action} from M{attackerSlot + 1} against {targetName}.",
            new(DuelLogTextId.AttackDeclared) { AttackerSlot = attackerSlot, TargetPlayer = opponent.Name, TargetSlot = targetSlot });
        return Applied(actor);
    }

    private static int FindMonsterSlot(DuelSeat player, Guid reference, bool owner)
    {
        var cards = player.Zones[ZoneType.FieldMonster].Cards;
        for (var slot = 0; slot < cards.Count; slot++)
            if (cards[slot]?.ReferenceFor(owner, ZoneType.FieldMonster) == reference) return slot;
        return -1;
    }

    private static bool CanReady(DuelSeat actor) => !actor.Ready && actor.SelectedDeckId is not null && actor.Zones[ZoneType.Deck].Cards.Count > 0;

    private bool CanStart(DuelSeat actor) => Seats.Count == 2 && Seats.All(s => s.Connection is not null && (s == actor || s.Ready));

    private DuelResult Decide(DuelSeat actor, DuelCommand cmd)
    {
        var request = _requests.Find(r => r.Id == cmd.Reference);
        if (request is null || (cmd.Action == DuelAction.Cancel ? actor != request.Plan.Actor : actor != request.Plan.Affected))
            return Rejected(actor, "This pending request is unavailable to you.");
        if (request.Status == PermissionStatus.Stale && cmd.Action == DuelAction.Approve)
            return Rejected(actor, "The requested resources changed; please submit a new request.");
        if (request.Status != PermissionStatus.Pending) return Rejected(actor, "This pending request is unavailable to you.");
        if (cmd.Action != DuelAction.Approve)
        {
            request.Status = cmd.Action == DuelAction.Cancel ? PermissionStatus.Canceled : PermissionStatus.Declined;
            Log(actor, cmd.Action == DuelAction.Cancel ? "Canceled a permission request." : "Declined a permission request.",
                new(cmd.Action == DuelAction.Cancel ? DuelLogTextId.PermissionCanceled : DuelLogTextId.PermissionDeclined));
            return Applied(actor);
        }
        if (!request.Plan.IsCurrent || request.Plan.Actor.Connection is null ||
            (request.Plan.Command.Action == DuelAction.View && _views.Values.Any(plan => plan.SameAction(request.Plan))))
        {
            MarkStale(actor, request);
            return Rejected(actor, "The requested resources changed; please submit a new request.");
        }
        if (!Apply(request.Plan))
        {
            MarkStale(actor, request);
            return Rejected(actor);
        }
        request.Status = PermissionStatus.Approved;
        Log(actor, "Approved and completed a permission request.", new(DuelLogTextId.PermissionApproved));
        return Applied(actor);
    }

    private void MarkStale(DuelSeat actor, DuelPermission request)
    {
        request.Status = PermissionStatus.Stale;
        Log(actor, "Closed a request whose resources were no longer current.", new(DuelLogTextId.PermissionStale));
    }

    private bool Apply(DuelPlan plan)
    {
        if (!plan.IsCurrent || !HasExtraAccess(plan)) return false;
        var cmd = plan.Command;
        var card = plan.Cards.FirstOrDefault();
        switch (cmd.Action)
        {
            case DuelAction.View:
                _views.Add(Guid.NewGuid(), plan);
                Log(plan.Actor, $"Opened a shared view of {plan.Cards.Length} card(s) in {DuelPlan.ZoneName(plan.Source.Type)}.",
                    new(DuelLogTextId.SharedViewOpened) { Count = plan.Cards.Length, Zone = plan.Source.Type });
                return true;
            case DuelAction.Shuffle:
                plan.Source.PrepareShuffle(_random).Apply();
                break;
            case DuelAction.Draw or DuelAction.Move:
                var moved = plan.Cards.Length > 1
                    ? plan.Source.TryMoveGroupTo(plan.Cards, plan.Destination!, cmd.DeckPosition)
                    : plan.Source.TryMoveTo(card!, plan.Destination!, cmd.Slot, cmd.DeckPosition, cmd.Enabled, cmd.Defense);
                if (!moved) return false;
                break;
            case DuelAction.Flip:
                plan.Source.SetCardState(card!, plan.Source.Type != ZoneType.Hand && cmd.Enabled, card!.Defense, !cmd.Enabled);
                break;
            case DuelAction.Position:
                plan.Source.SetCardState(card!, card!.FaceDown, cmd.Enabled, card.Revealed);
                break;
            case DuelAction.Reveal:
                plan.Source.SetCardState(card!, false, false, cmd.Enabled);
                break;
            default:
                return false;
        }
        bool? faceDown = cmd.Action == DuelAction.Move && DuelZones.IsField(plan.Destination!.Type) ? cmd.Enabled : null;
        var outcome = faceDown switch { true => " (face down)", false => " (face up)", _ => "" };
        Log(plan.Actor, $"Completed action to {plan.Summary}{outcome}.",
            new(DuelLogTextId.ActionCompleted) { Action = cmd.Action, Summary = plan.SummaryText, FaceDown = faceDown });
        foreach (var entry in _views.Where(pair => !pair.Value.CardsStillPresent).ToArray())
        {
            _views.Remove(entry.Key);
            Log(plan.Actor, "Ended a shared card view because its cards changed.", new(DuelLogTextId.SharedViewChanged));
        }
        return true;
    }

    private void CloseAccess(DuelSeat seat)
    {
        foreach (var request in _requests.Where(r => r.Status == PermissionStatus.Pending && (r.Plan.Actor == seat || r.Plan.Affected == seat)))
        {
            request.Status = PermissionStatus.Canceled;
            Log(seat, "Closed a pending permission request.", new(DuelLogTextId.PermissionClosed));
        }
        foreach (var entry in _views.Where(pair => pair.Value.Actor == seat || pair.Value.Affected == seat).ToArray())
        {
            _views.Remove(entry.Key);
            Log(seat, "Ended a shared card view.", new(DuelLogTextId.SharedViewEnded));
        }
    }

    private void Log(DuelSeat actor, string message, DuelLogText text) =>
        _log.Add(new(_log.Count + 1, clock.GetUtcNow(), actor.Number, actor.Name, message) { Text = text });
    private static DuelResult Applied(DuelSeat actor) => new(DuelStatus.Applied, actor.NextSequence, "Action completed.");
    private static DuelResult Rejected(DuelSeat actor, string message = "That action is unavailable.") => new(DuelStatus.Rejected, actor.NextSequence, message);
}
