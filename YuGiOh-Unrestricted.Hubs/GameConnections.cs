using System.Data.Common;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public sealed class GameConnections(IHubContext<GameHub> hub, SessionStore sessions, ILogger<GameConnections> logger)
{
    public async Task<SessionIdentity?> ValidateAsync(HubCallerContext connection)
    {
        if (connection.ConnectionAborted.IsCancellationRequested) return null;
        try { return await sessions.ValidateAsync(connection.User); }
        catch (DbException error)
        {
            logger.LogWarning("Duel session validation failed ({ErrorType}).", error.GetType().Name);
            return null;
        }
    }

    // The transport accepts only a single recipient view, never the room's internal state.
    public async Task<bool> SendAsync(HubCallerContext connection, DuelView view)
    {
        if (await ValidateAsync(connection) is null) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await hub.Clients.Client(connection.ConnectionId).SendAsync("UpdateMatch", view, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            logger.LogWarning("Duel update delivery failed ({ErrorType}).", error.GetType().Name);
            return false;
        }
    }
}
