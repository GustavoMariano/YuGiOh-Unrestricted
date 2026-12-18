using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

public interface IMatchRuntime
{
    Task AttachAsync(MatchRoster room, Guid userId, HubCallerContext connection);
    Task<DuelView> SyncAsync(MatchRoster room, Guid userId, HubCallerContext connection);
    Task<DuelResult> ExecuteAsync(MatchRoster room, Guid userId, HubCallerContext connection, DuelCommand command);
    Task DetachAsync(Guid roomId, string connectionId);
}

public sealed class MatchRuntime(GameConnections delivery, IServiceScopeFactory scopes, TimeProvider clock, ILogger<MatchRuntime> logger) : IMatchRuntime
{
    private readonly ConcurrentDictionary<Guid, DuelState> _matches = new();

    public async Task AttachAsync(MatchRoster room, Guid userId, HubCallerContext connection)
    {
        var duel = _matches.GetOrAdd(room.Id, _ => new DuelState(room.Code, clock));
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var seat = await ValidateAsync(duel, room, userId, connection);
            if (seat.Connection is { } prior && prior.ConnectionId != connection.ConnectionId)
            {
                duel.Disconnected(seat);
                prior.Abort();
            }
            seat.Connection = connection;
            duel.Changed();
            await PublishAsync(duel);
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<DuelView> SyncAsync(MatchRoster room, Guid userId, HubCallerContext connection)
    {
        var duel = GetJoined(room.Id);
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var revision = duel.Revision;
            var seat = await ValidateAsync(duel, room, userId, connection);
            RequireBinding(seat, connection);
            await DropInvalidAsync(duel);
            if (duel.Revision != revision) await PublishAsync(duel);
            RequireBinding(seat, connection);
            return duel.Project(seat);
        }
        finally { duel.Gate.Release(); }
    }

    public async Task<DuelResult> ExecuteAsync(MatchRoster room, Guid userId, HubCallerContext connection, DuelCommand command)
    {
        var duel = GetJoined(room.Id);
        await duel.Gate.WaitAsync(connection.ConnectionAborted);
        try
        {
            var revision = duel.Revision;
            var seat = await ValidateAsync(duel, room, userId, connection);
            RequireBinding(seat, connection);
            Deck? deck = null;
            if (duel.NeedsDeck(seat, command))
            {
                await using var scope = scopes.CreateAsyncScope();
                try
                {
                    deck = await scope.ServiceProvider.GetRequiredService<IDeckService>()
                        .GetDeckForDuelAsync(userId, command.Reference, connection.ConnectionAborted);
                }
                catch (Exception error) when (error is DbException or FormatException or OverflowException)
                {
                    logger.LogWarning("The selected duel deck could not be read ({ErrorType}).", error.GetType().Name);
                }
            }

            // Revalidate both seats before any command, including the requester's session on approval.
            await DropInvalidAsync(duel);
            RequireBinding(seat, connection);
            var result = duel.Execute(seat, command, deck);
            if (duel.Revision != revision) await PublishAsync(duel);
            return result;
        }
        finally { duel.Gate.Release(); }
    }

    public async Task DetachAsync(Guid roomId, string connectionId)
    {
        if (!_matches.TryGetValue(roomId, out var duel)) return;
        await duel.Gate.WaitAsync();
        try
        {
            var seat = duel.Seats.Find(s => s.Connection?.ConnectionId == connectionId);
            if (seat is null) return;
            duel.Disconnected(seat);
            await PublishAsync(duel);
        }
        finally { duel.Gate.Release(); }
    }

    private DuelState GetJoined(Guid roomId) => _matches.TryGetValue(roomId, out var duel) ? duel
        : throw new HubException("Join an authorized battle first.");

    private async Task<DuelSeat> ValidateAsync(DuelState duel, MatchRoster room, Guid userId, HubCallerContext connection)
    {
        if ((await delivery.ValidateAsync(connection))?.UserId != userId || !duel.UpdateRoster(room))
            throw new HubException("Battle is unavailable to this account.");
        return duel.Seats.Find(seat => seat.UserId == userId) ?? throw new HubException("Battle is unavailable to this account.");
    }

    private static void RequireBinding(DuelSeat seat, HubCallerContext connection)
    {
        if (seat.Connection?.ConnectionId != connection.ConnectionId || connection.ConnectionAborted.IsCancellationRequested)
            throw new HubException("This connection has no active seat.");
    }

    private async Task DropInvalidAsync(DuelState duel)
    {
        foreach (var seat in duel.Seats)
            if (seat.Connection is { } connection && await delivery.ValidateAsync(connection) is null)
            {
                duel.Disconnected(seat);
                connection.Abort();
            }
    }

    private async Task PublishAsync(DuelState duel)
    {
        await DropInvalidAsync(duel);
        long revision;
        do
        {
            revision = duel.Revision;
            foreach (var seat in duel.Seats)
                if (seat.Connection is { } connection && !await delivery.SendAsync(connection, duel.Project(seat)))
                {
                    duel.Disconnected(seat);
                    connection.Abort();
                }
        }
        while (duel.Revision != revision);
    }
}
