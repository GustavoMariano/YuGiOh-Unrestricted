using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

public interface IMatchRuntime
{
    Task<DuelView> AttachAsync(MatchRoster room, Guid userId, HubCallerContext connection, long? generation = null);
    Task<DuelView> SyncAsync(MatchRoster room, Guid userId, HubCallerContext connection);
    Task<DuelLogRange> ReadLogAsync(MatchRoster room, Guid userId, HubCallerContext connection, long after);
    Task<bool> SendChatAsync(MatchRoster room, Guid userId, HubCallerContext connection, string? message);
    Task<DuelResult> ExecuteAsync(MatchRoster room, Guid userId, HubCallerContext connection, DuelCommand command);
    Task DetachAsync(Guid roomId, string connectionId);
    Task LeavePageAsync(Guid roomId, Guid userId, long generation, string connectionId, bool reconnecting);
}

public sealed class MatchRuntime(GameConnections delivery, IServiceScopeFactory scopes, MatchSeats seats, TimeProvider clock,
    IOptions<DuelRuntimeOptions> policy, ILogger<MatchRuntime> logger) : IMatchRuntime, IAsyncDisposable
{
    public const string Replaced = "This battle connection was replaced by another tab or browser.";
    public const string Expired = "This battle expired while both players were disconnected.";
    public const string Interrupted = "This battle was interrupted and its state is no longer available.";
    public const string LegacyUnavailable = "This older battle has no recorded state and is unavailable.";
    public const string Unavailable = "Battle is unavailable to this account.";

    private sealed class Room(string code, TimeProvider time, DateTimeOffset expiresAt)
    {
        public DuelState Duel { get; } = new(code, time);
        public Dictionary<int, DuelDelivery> Deliveries { get; } = [];
        public bool Verified { get; set; }
        public bool Retired { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; } = expiresAt;
    }

    private readonly ConcurrentDictionary<Guid, Room> _matches = new();
    private readonly ConcurrentDictionary<DuelDelivery, byte> _workers = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _shutdownLock = new();
    private Task? _shutdownTask;
    internal int RoomCount => _matches.Count;
    internal int DeliveryCount => _workers.Count;

    public async Task<DuelView> AttachAsync(MatchRoster roster, Guid userId, HubCallerContext connection, long? generation = null)
    {
        _shutdown.Token.ThrowIfCancellationRequested();
        if (!_matches.TryGetValue(roster.Id, out var room))
        {
            if (generation is not null || roster.Status != MatchRuntimeStatus.Waiting) throw UnavailableRoom(roster.Status);
            room = _matches.GetOrAdd(roster.Id, _ => new Room(roster.Code, clock, clock.GetUtcNow().AddSeconds(policy.Value.RetentionSeconds)));
        }

        var duel = room.Duel;
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            if (room.Retired) throw new HubException(Expired);
            if (!room.Verified)
            {
                // The caller may have read a Waiting roster before another request expired it.
                var status = await seats.GetStatusAsync(roster.Id, connection.ConnectionAborted);
                if (status != MatchRuntimeStatus.Waiting)
                {
                    Retire(roster.Id, room);
                    throw UnavailableRoom(status);
                }
                room.Verified = true;
                room.ExpiresAt = clock.GetUtcNow().AddSeconds(policy.Value.RetentionSeconds);
            }

            var seat = await ValidateAsync(duel, roster, userId, connection);
            await DropInvalidAsync(room);
            if (await ExpireIfDueAsync(roster.Id, room, connection.ConnectionAborted)) throw new HubException(Expired);
            if (generation is { } previous && (previous < 1 || previous != seat.Generation)) throw new HubException(Replaced);
            if (seat.Connection?.ConnectionId == connection.ConnectionId) return duel.Project(seat);

            if (seat.Connection is not null) Disconnect(room, seat, reconnecting: false);
            if (generation is null) seat.Generation++;
            seat.Connection = connection;
            seat.ReconnectUntil = null;
            room.ExpiresAt = null;
            var link = new DuelDelivery(connection, _shutdown.Token);
            room.Deliveries.Add(seat.Number, link);
            _workers.TryAdd(link, 0);
            _ = RunDeliveryAsync(roster.Id, connection.ConnectionId, link);
            duel.Changed();
            Publish(room);
            return duel.Project(seat);
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<DuelView> SyncAsync(MatchRoster roster, Guid userId, HubCallerContext connection)
    {
        var room = GetJoined(roster);
        var duel = room.Duel;
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var revision = duel.Revision;
            var seat = FindSeat(duel, roster, userId);
            RequireBinding(seat, connection);
            await RevalidateBoundAsync(room, seat, connection);
            if (duel.Revision != revision) Publish(room);
            RequireBinding(seat, connection);
            return duel.Project(seat);
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<DuelResult> ExecuteAsync(MatchRoster roster, Guid userId, HubCallerContext connection, DuelCommand command)
    {
        var room = GetJoined(roster);
        var duel = room.Duel;
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var revision = duel.Revision;
            var seat = FindSeat(duel, roster, userId);
            RequireBinding(seat, connection);
            var deck = duel.NeedsDeck(seat, command) ? await LoadDeckAsync(userId, command.Reference, connection.ConnectionAborted) : null;
            // Include the requester's live session when the affected seat approves an action.
            await RevalidateBoundAsync(room, seat, connection);
            if (duel.Revision != revision) Publish(room);
            RequireBinding(seat, connection);

            var pendingTransition = duel.NextStatus(seat, command);
            var result = pendingTransition is { } next && !await SaveTransitionAsync(roster.Id, duel.Status, next)
                ? duel.TransitionFailed(seat, command)
                : duel.Execute(seat, command, deck);
            if (duel.Revision != revision) Publish(room);
            return result;
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<bool> SendChatAsync(MatchRoster roster, Guid userId, HubCallerContext connection, string? message)
    {
        var room = GetJoined(roster);
        var duel = room.Duel;
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var revision = duel.Revision;
            var sender = FindSeat(duel, roster, userId);
            RequireBinding(sender, connection);
            await RevalidateBoundAsync(room, sender, connection);
            RequireBinding(sender, connection);
            var accepted = duel.SendChat(sender, message);
            if (duel.Revision != revision) Publish(room);
            return accepted;
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<DuelLogRange> ReadLogAsync(MatchRoster roster, Guid userId, HubCallerContext connection, long after)
    {
        var room = GetJoined(roster);
        var duel = room.Duel;
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var seat = await ValidateAsync(duel, roster, userId, connection);
            RequireBinding(seat, connection);
            if (after < 0 || after > duel.LogCount) throw new HubException("Invalid duel history cursor.");
            return duel.LogAfter(seat, (int)after);
        }
        finally { duel.Gate.Release(); }
    }

    public Task DetachAsync(Guid roomId, string connectionId) =>
        DetachAsync(roomId, connectionId, userId: null, generation: null, reconnecting: true);

    public Task LeavePageAsync(Guid roomId, Guid userId, long generation, string connectionId, bool reconnecting) =>
        DetachAsync(roomId, connectionId, userId, generation, reconnecting);

    private async Task DetachAsync(Guid roomId, string connectionId, Guid? userId, long? generation, bool reconnecting)
    {
        if (!_matches.TryGetValue(roomId, out var room)) return;
        var duel = room.Duel;
        await duel.Gate.WaitAsync();
        try
        {
            var seat = duel.Seats.Find(s => s.Connection?.ConnectionId == connectionId &&
                (userId is null || s.UserId == userId) && (generation is null || s.Generation == generation));
            if (room.Retired || seat is null) return;
            Disconnect(room, seat, reconnecting);
            Publish(room);
        }
        finally { duel.Gate.Release(); }
    }

    internal async Task SweepAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (id, room) in _matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!room.Duel.Gate.Wait(0)) continue;
            try
            {
                if (room.Retired) continue;
                if (!room.Verified)
                {
                    if (room.ExpiresAt <= clock.GetUtcNow()) Retire(id, room);
                    continue;
                }
                var revision = room.Duel.Revision;
                await DropInvalidAsync(room);
                var now = clock.GetUtcNow();
                foreach (var seat in room.Duel.Seats)
                {
                    if (seat.ReconnectUntil is { } until && until <= now)
                    {
                        seat.ReconnectUntil = null;
                        room.Duel.Changed();
                    }
                }
                if (!await ExpireIfDueAsync(id, room, cancellationToken) && room.Duel.Revision != revision) Publish(room);
            }
            finally { room.Duel.Gate.Release(); }
        }
    }

    private async Task<bool> ExpireIfDueAsync(Guid id, Room room, CancellationToken cancellationToken)
    {
        if (room.ExpiresAt is not { } deadline || deadline > clock.GetUtcNow()) return false;
        try
        {
            await seats.TryTransitionAsync(id, room.Duel.Status, MatchRuntimeStatus.Expired, cancellationToken);
            Retire(id, room);
        }
        catch (DbException error)
        {
            // The deadline still denies reentry. Keep the entry so cleanup can retry persistence.
            logger.LogWarning("Duel expiry could not be stored ({ErrorType}).", error.GetType().Name);
        }
        return true;
    }

    private void Retire(Guid id, Room room)
    {
        room.Retired = true;
        _matches.TryRemove(new KeyValuePair<Guid, Room>(id, room));
    }

    private Room GetJoined(MatchRoster roster) =>
        _matches.TryGetValue(roster.Id, out var room) ? room : throw UnavailableRoom(roster.Status);

    private static HubException UnavailableRoom(MatchRuntimeStatus? status) => new(status switch
    {
        MatchRuntimeStatus.Expired => Expired,
        MatchRuntimeStatus.Started or MatchRuntimeStatus.Finished => Interrupted,
        MatchRuntimeStatus.Unknown => LegacyUnavailable,
        _ => Unavailable
    });

    private async Task<DuelSeat> ValidateAsync(DuelState duel, MatchRoster room, Guid userId, HubCallerContext connection)
    {
        if ((await delivery.ValidateAsync(connection))?.UserId != userId)
            throw new HubException(Unavailable);
        return FindSeat(duel, room, userId);
    }

    private static DuelSeat FindSeat(DuelState duel, MatchRoster room, Guid userId)
    {
        if (!duel.UpdateRoster(room)) throw new HubException(Unavailable);
        return duel.Seats.Find(seat => seat.UserId == userId) ?? throw new HubException(Unavailable);
    }

    private static void RequireBinding(DuelSeat seat, HubCallerContext connection)
    {
        if (seat.Connection?.ConnectionId != connection.ConnectionId || connection.ConnectionAborted.IsCancellationRequested)
            throw new HubException(Replaced);
    }

    private async Task RevalidateBoundAsync(Room room, DuelSeat actor, HubCallerContext connection)
    {
        // Keep a fresh under-gate check for each seat. Validate the actor after any deck load or peer lookup.
        await DropInvalidAsync(room, actor);
        if ((await delivery.ValidateAsync(connection))?.UserId == actor.UserId) return;
        Disconnect(room, actor, reconnecting: false);
        Publish(room);
        throw new HubException("Session expired or revoked.");
    }

    private async Task DropInvalidAsync(Room room, DuelSeat? except = null)
    {
        foreach (var seat in room.Duel.Seats)
            if (seat != except && seat.Connection is { } connection && await delivery.ValidateAsync(connection) is null)
                Disconnect(room, seat, reconnecting: connection.ConnectionAborted.IsCancellationRequested);
    }

    private void Disconnect(Room room, DuelSeat seat, bool reconnecting)
    {
        var connection = seat.Connection;
        seat.ReconnectUntil = reconnecting ? clock.GetUtcNow().AddSeconds(policy.Value.ReconnectingSeconds) : null;
        if (room.Deliveries.Remove(seat.Number, out var link)) link.Stop();
        room.Duel.Disconnected(seat);
        if (room.Duel.Seats.All(s => s.Connection is null))
            room.ExpiresAt ??= clock.GetUtcNow().AddSeconds(policy.Value.RetentionSeconds);
        if (connection is not null && !connection.ConnectionAborted.IsCancellationRequested) connection.Abort();
    }

    private static void Publish(Room room)
    {
        foreach (var link in room.Deliveries.Values) link.Invalidate(room.Duel.Revision);
        foreach (var seat in room.Duel.Seats)
            if (room.Deliveries.TryGetValue(seat.Number, out var link)) link.Publish(room.Duel.ProjectUpdate(seat));
    }

    private async Task RunDeliveryAsync(Guid roomId, string connectionId, DuelDelivery link)
    {
        try
        {
            await link.RunAsync(delivery, TimeSpan.FromSeconds(policy.Value.SendTimeoutSeconds),
                () => DetachAsync(roomId, connectionId));
        }
        catch (Exception error)
        {
            logger.LogError(error, "The duel delivery worker failed.");
            try { await DetachAsync(roomId, connectionId); }
            catch (Exception detachError) { logger.LogError(detachError, "The failed duel delivery could not be detached."); }
        }
        finally { _workers.TryRemove(link, out _); }
    }

    private async Task<Deck?> LoadDeckAsync(Guid userId, Guid deckId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            return await scope.ServiceProvider.GetRequiredService<IDeckService>().GetDeckForDuelAsync(userId, deckId, cancellationToken);
        }
        catch (Exception error) when (error is DbException or FormatException or OverflowException)
        {
            logger.LogWarning("The selected duel deck could not be read ({ErrorType}).", error.GetType().Name);
            return null;
        }
    }

    private async Task<bool> SaveTransitionAsync(Guid roomId, MatchRuntimeStatus expected, MatchRuntimeStatus next)
    {
        try { return await seats.TryTransitionAsync(roomId, expected, next, _shutdown.Token); }
        catch (DbException error)
        {
            logger.LogWarning("Duel lifecycle could not be stored ({ErrorType}).", error.GetType().Name);
            return false;
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_shutdownLock) return new ValueTask(_shutdownTask ??= ShutdownAsync());
    }

    private async Task ShutdownAsync()
    {
        await _shutdown.CancelAsync();
        var links = _workers.Keys.ToArray();
        foreach (var link in links) link.Stop();
        await Task.WhenAll(links.Select(link => link.Completion));
        _matches.Clear();
        _shutdown.Dispose();
    }
}
