using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public sealed class GameConnections(IHubContext<GameHub> hub, SessionStore sessions)
{
    public Task<SessionIdentity?> ValidateAsync(HubCallerContext connection) =>
        connection.ConnectionAborted.IsCancellationRequested
            ? Task.FromResult<SessionIdentity?>(null)
            : sessions.ValidateAsync(connection.User);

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
    }
}
