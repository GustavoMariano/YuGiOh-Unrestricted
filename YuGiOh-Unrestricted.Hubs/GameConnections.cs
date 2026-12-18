using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public sealed class GameConnections(IHubContext<GameHub> hub, SessionStore sessions)
{
    private readonly ConcurrentDictionary<string, (string Code, HubCallerContext Connection)> _subscriptions = new();

    public void Subscribe(string code, HubCallerContext connection) =>
        _subscriptions[connection.ConnectionId] = (code, connection);

    public void Remove(string connectionId) => _subscriptions.TryRemove(connectionId, out _);

    public async Task BroadcastAsync(string code, RuntimeMatch? snapshot)
    {
        // Groups themselves do not revalidate authentication when sending a message.
        foreach (var (id, subscription) in _subscriptions)
        {
            var connection = subscription.Connection;
            if (subscription.Code != code || connection.ConnectionAborted.IsCancellationRequested)
                continue;

            if (await sessions.ValidateAsync(connection.User) is null)
            {
                Remove(id);
                connection.Abort();
                continue;
            }

            if (_subscriptions.TryGetValue(id, out var current) && current == subscription)
                await hub.Clients.Client(id).SendAsync("UpdateMatch", snapshot);
        }
    }
}
