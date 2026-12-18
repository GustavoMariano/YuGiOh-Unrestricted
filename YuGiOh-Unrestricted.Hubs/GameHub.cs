using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public class GameHub(IMatchRuntime runtime, SessionStore sessions, GameConnections connections) : Hub
{
    public override async Task OnConnectedAsync()
    {
        await RequireSessionAsync();
        await Clients.Caller.SendAsync("SetConnectionId", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public async Task JoinGroup(string battleCode)
    {
        await RequireSessionAsync();
        connections.Subscribe(battleCode, Context);
    }

    public async Task JoinBattle(string battleCode)
    {
        var identity = await RequireSessionAsync();
        connections.Subscribe(battleCode, Context);
        await runtime.AttachConnectionAsync(battleCode, identity.UserId, identity.Nickname, Context.ConnectionId);
    }


    public async Task RequestSync(string battleCode)
    {
        await RequireSessionAsync();
        var m = runtime.GetOrCreate(battleCode);
        await Clients.Caller.SendAsync("UpdateMatch", m);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    private async Task<SessionIdentity> RequireSessionAsync()
    {
        var session = await sessions.ValidateAsync(Context.User, Context.ConnectionAborted);
        if (session is not null)
            return session;

        Context.Abort();
        throw new HubException("Session expired or revoked.");
    }
}
