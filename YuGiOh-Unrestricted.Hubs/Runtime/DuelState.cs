using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

internal sealed class DuelState(string code, TimeProvider clock)
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public List<DuelSeat> Seats { get; } = [];
    public long Revision { get; private set; }
    private readonly List<DuelPermission> _requests = [];
    private readonly Dictionary<Guid, DuelPlan> _views = [];
    private readonly List<DuelLogEntry> _log = [];
    private bool _started;
    private bool _finished;
    private string _coin = "";
    private int? _dice;

    public bool UpdateRoster(MatchRoster roster)
    {
        if (Seats.Any(s => !roster.Seats.Any(member => member.UserId == s.UserId && member.Number == s.Number))) return false;
        foreach (var member in roster.Seats)
        {
            var seat = Seats.Find(s => s.UserId == member.UserId);
            if (seat is null) Seats.Add(new DuelSeat(member.Number, member.UserId, member.Nickname));
            else seat.Name = member.Nickname;
        }
        return true;
    }

    public DuelView Project(DuelSeat viewer) => new(code, Revision, viewer.NextSequence, _started, _finished,
        viewer.Project(true), Seats.Find(s => s != viewer)?.Project(false), _coin, _dice,
        _requests.Where(r => r.Status == PermissionStatus.Pending).Concat(
            _requests.Where(r => r.Status != PermissionStatus.Pending).TakeLast(12)).Select(r => r.Project()).ToArray(),
        _views.Select(pair => new SharedView(pair.Key, pair.Value.Actor.Number, pair.Value.Affected.Number,
            pair.Value.Summary, pair.Value.Actor == viewer
                ? pair.Value.Cards.OrderBy(c => c.HiddenReference).Select(c => c.Details).ToArray() : null)).ToArray(),
        _log.ToArray());

    public void Changed()
    {
        Revision++;
        var recent = _requests.Where(request => request.Status != PermissionStatus.Pending).TakeLast(12).ToHashSet();
        _requests.RemoveAll(request => request.Status != PermissionStatus.Pending && !recent.Contains(request));
    }

    public void Disconnected(DuelSeat seat)
    {
        seat.Connection = null;
        if (!_started) seat.Ready = false;
        if (seat.AllowOpponent)
        {
            seat.AllowOpponent = false;
            Log(seat, "General permission ended on disconnect.");
        }
        CloseAccess(seat);
        Changed();
    }

    public DuelResult Execute(DuelSeat actor, DuelCommand command, Deck? selectedDeck)
    {
        if (command.Sequence != actor.NextSequence)
            return new(DuelStatus.OutOfSequence, actor.NextSequence, "This command was already handled or is out of date.");
        actor.NextSequence++;
        Changed();
        if (_finished) return Rejected(actor, "The duel has ended.");

        switch (command.Action)
        {
            case DuelAction.SelectDeck:
                if (_started || selectedDeck is null || selectedDeck.Cards.Count == 0)
                    return Rejected(actor, "Choose an available non-empty deck you own before starting.");
                actor.Zones[ZoneType.Deck].Replace(selectedDeck.Cards.SelectMany(entry =>
                    Enumerable.Range(0, entry.Count).Select(_ => DuelCard.FromCatalog(entry.Card))));
                actor.Ready = false;
                return Applied(actor);
            case DuelAction.Ready:
                if (_started || actor.Ready || actor.Zones[ZoneType.Deck].Cards.Count == 0) return Rejected(actor);
                actor.Ready = true;
                if (Seats.Count == 2 && Seats.All(s => s.Ready && s.Connection is not null))
                {
                    foreach (var seat in Seats) seat.Zones[ZoneType.Deck].Shuffle();
                    _started = true;
                    Log(actor, "The duel started and both decks were shuffled.");
                }
                return Applied(actor);
        }

        if (!_started) return Rejected(actor, "Start the duel first.");
        switch (command.Action)
        {
            case DuelAction.Life:
                var previousLife = actor.Life;
                var life = (long)previousLife + command.Delta;
                if (command.Target != 0 && command.Target != actor.Number)
                    return Rejected(actor, "Only you can change your life points.");
                if (life is < int.MinValue or > int.MaxValue || command.Delta == 0) return Rejected(actor);
                actor.Life = (int)life;
                Log(actor, $"Changed own life points from {previousLife} to {life}.");
                return Applied(actor);
            case DuelAction.Coin:
                _coin = Random.Shared.Next(2) == 0 ? "Heads" : "Tails";
                Log(actor, $"Coin: {_coin}.");
                return Applied(actor);
            case DuelAction.Dice:
                _dice = Random.Shared.Next(1, 7);
                Log(actor, $"Dice: {_dice}.");
                return Applied(actor);
            case DuelAction.SetPermission:
                if (actor.AllowOpponent == command.Enabled) return Applied(actor);
                actor.AllowOpponent = command.Enabled;
                Log(actor, command.Enabled ? "Enabled general permission for the opponent." : "Disabled general permission for the opponent.");
                return Applied(actor);
            case DuelAction.Approve or DuelAction.Decline or DuelAction.Cancel:
                return Decide(actor, command);
            case DuelAction.EndView:
                if (!_views.TryGetValue(command.Reference, out var shared) || (actor != shared.Actor && actor != shared.Affected))
                    return Rejected(actor, "This viewing session has ended.");
                _views.Remove(command.Reference);
                Log(actor, "Ended a shared card view.");
                return Applied(actor);
            case DuelAction.EndDuel:
                _finished = true;
                foreach (var seat in Seats)
                {
                    seat.AllowOpponent = false;
                    CloseAccess(seat);
                }
                Log(actor, "Ended the duel.");
                return Applied(actor);
        }

        var plan = Plan(actor, command);
        if (plan is null) return Rejected(actor, "The card, zone or target is unavailable for that action.");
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
        Log(actor, $"Requested permission to {plan.Summary}.");
        return new(DuelStatus.Pending, actor.NextSequence, "Waiting for the opponent's permission.");
    }

    private DuelPlan? Plan(DuelSeat actor, DuelCommand cmd)
    {
        var target = cmd.Target == 0 ? actor : Seats.Find(s => s.Number == cmd.Target);
        if (target is null) return null;
        var deck = target.Zones[ZoneType.Deck];
        switch (cmd.Action)
        {
            case DuelAction.Draw:
                return deck.Cards.FirstOrDefault() is { } top
                    ? new(cmd, actor, target, deck, null, [top], $"draw one card from {target.Name}'s deck") : null;
            case DuelAction.Shuffle:
                return deck.Cards.Count > 1 ? new(cmd, actor, target, deck, null, [], $"shuffle {target.Name}'s deck") : null;
            case DuelAction.View:
                return PlanView(actor, target, cmd);
            case DuelAction.Move or DuelAction.Flip or DuelAction.Position or DuelAction.Reveal:
                foreach (var owner in Seats)
                foreach (var zone in owner.Zones.Values)
                {
                    var card = zone.Cards.OfType<DuelCard>().FirstOrDefault(c => c.ReferenceFor(owner == actor, zone.Type) == cmd.Reference);
                    if (card is null) continue;
                    var affected = owner == actor && cmd.Action == DuelAction.Move ? target : owner;
                    if (cmd.Action != DuelAction.Move)
                    {
                        var operation = cmd.Action switch { DuelAction.Flip => "flip a card", DuelAction.Position => "change a card's position", _ => "change a card's visibility" };
                        return new(cmd, actor, affected, zone, null, [card], $"{operation} in {owner.Name}'s {ZoneName(zone.Type)}");
                    }
                    if (!target.Zones.TryGetValue(cmd.Zone, out var destination) || !Enum.IsDefined(cmd.DeckPosition) || !destination.CanInsert(cmd.Slot)) return null;
                    return new(cmd, actor, affected, zone, destination, [card],
                        $"move a card from {owner.Name}'s {ZoneName(zone.Type)} to {target.Name}'s {ZoneName(destination.Type)}");
                }
                break;
        }
        return null;
    }

    private static DuelPlan? PlanView(DuelSeat actor, DuelSeat target, DuelCommand command)
    {
        if (actor == target || !target.Zones.TryGetValue(command.Zone, out var zone)) return null;
        var cards = zone.Cards.OfType<DuelCard>().ToArray();
        if (command.Selection is { } selection)
        {
            var references = selection.ToHashSet();
            cards = cards.Where(c => references.Contains(c.ReferenceFor(false, zone.Type))).ToArray();
            if (cards.Length != selection.Length) return null;
        }
        else if (zone.Type is not (ZoneType.Deck or ZoneType.Hand)) return null;
        if (!cards.Any(c => !c.IsPublic(zone.Type))) return null;
        return new(command, actor, target, zone, null, cards, $"view {cards.Length} card(s) in {target.Name}'s {ZoneName(zone.Type)}");
    }

    private DuelResult Decide(DuelSeat actor, DuelCommand cmd)
    {
        var request = _requests.Find(r => r.Id == cmd.Reference && r.Status == PermissionStatus.Pending);
        if (request is null || (cmd.Action == DuelAction.Cancel ? actor != request.Plan.Actor : actor != request.Plan.Affected))
            return Rejected(actor, "This pending request is unavailable to you.");
        if (cmd.Action != DuelAction.Approve)
        {
            request.Status = cmd.Action == DuelAction.Cancel ? PermissionStatus.Canceled : PermissionStatus.Declined;
            Log(actor, cmd.Action == DuelAction.Cancel ? "Canceled a permission request." : "Declined a permission request.");
            return Applied(actor);
        }
        if (!request.Plan.IsCurrent || request.Plan.Actor.Connection is null ||
            (request.Plan.Command.Action == DuelAction.View && _views.Values.Any(plan => plan.SameAction(request.Plan))))
        {
            request.Status = PermissionStatus.Stale;
            Log(actor, "Closed a request whose resources were no longer current.");
            return Rejected(actor, "The requested resources changed; please submit a new request.");
        }
        // Consume the pending request before applying; the room gate covers both transitions.
        request.Status = PermissionStatus.Approved;
        if (!Apply(request.Plan))
        {
            request.Status = PermissionStatus.Stale;
            return Rejected(actor);
        }
        Log(actor, "Approved and completed a permission request.");
        return Applied(actor);
    }

    private bool Apply(DuelPlan plan)
    {
        if (!plan.IsCurrent) return false;
        var cmd = plan.Command;
        var card = plan.Cards.FirstOrDefault();
        switch (cmd.Action)
        {
            case DuelAction.View:
                _views.Add(Guid.NewGuid(), plan);
                Log(plan.Actor, $"Opened a shared view of {plan.Cards.Length} card(s) in {ZoneName(plan.Source.Type)}.");
                return true;
            case DuelAction.Shuffle:
                plan.Source.Shuffle();
                break;
            case DuelAction.Draw:
                Move(plan.Source, plan.Affected.Zones[ZoneType.Hand], card!, cmd);
                break;
            case DuelAction.Move:
                Move(plan.Source, plan.Destination!, card!, cmd);
                break;
            case DuelAction.Flip:
                card!.FaceDown = cmd.Enabled;
                card.Revealed = !cmd.Enabled;
                plan.Source.Changed();
                card.RenewReferences();
                break;
            case DuelAction.Position:
                card!.Defense = cmd.Enabled;
                plan.Source.Changed();
                card.RenewReferences();
                break;
            case DuelAction.Reveal:
                card!.Revealed = cmd.Enabled;
                plan.Source.Changed();
                card.RenewReferences();
                break;
            default:
                return false;
        }
        var outcome = cmd.Action == DuelAction.Move && plan.Destination!.Type is ZoneType.FieldMonster or ZoneType.FieldSpellTrap or ZoneType.FieldMagic
            ? (cmd.Enabled ? " (face down)" : " (face up)") : "";
        Log(plan.Actor, $"Completed action to {plan.Summary}{outcome}.");
        foreach (var entry in _views.Where(pair => !pair.Value.CardsStillPresent).ToArray())
        {
            _views.Remove(entry.Key);
            Log(plan.Actor, "Ended a shared card view because its cards changed.");
        }
        return true;
    }

    private static void Move(DuelZone source, DuelZone destination, DuelCard card, DuelCommand command)
    {
        source.Remove(card);
        destination.Insert(card, command.Slot, command.DeckPosition);
        var field = destination.Type is ZoneType.FieldMonster or ZoneType.FieldSpellTrap or ZoneType.FieldMagic;
        card.FaceDown = destination.Type == ZoneType.Deck || (field && command.Enabled);
        card.Defense = field && command.Defense;
        card.Revealed = destination.Type == ZoneType.Graveyard || (field && !command.Enabled);
        card.RenewReferences();
    }

    private void CloseAccess(DuelSeat seat)
    {
        foreach (var request in _requests.Where(r => r.Status == PermissionStatus.Pending && (r.Plan.Actor == seat || r.Plan.Affected == seat)))
        {
            request.Status = PermissionStatus.Canceled;
            Log(seat, "Closed a pending permission request.");
        }
        foreach (var entry in _views.Where(pair => pair.Value.Actor == seat || pair.Value.Affected == seat).ToArray())
        {
            _views.Remove(entry.Key);
            Log(seat, "Ended a shared card view.");
        }
    }

    private static string ZoneName(ZoneType type) => type switch
    {
        ZoneType.FieldMonster => "monster field", ZoneType.FieldSpellTrap => "spell/trap field", ZoneType.FieldMagic => "field zone",
        _ => type.ToString().ToLowerInvariant()
    };

    private void Log(DuelSeat actor, string message) => _log.Add(new(_log.Count + 1, clock.GetUtcNow(), actor.Number, actor.Name, message));
    private static DuelResult Applied(DuelSeat actor) => new(DuelStatus.Applied, actor.NextSequence, "Action completed.");
    private static DuelResult Rejected(DuelSeat actor, string message = "That action is unavailable.") => new(DuelStatus.Rejected, actor.NextSequence, message);
}
