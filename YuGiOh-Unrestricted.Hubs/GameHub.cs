using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public sealed class GameHub(IMatchRuntime runtime, SessionStore sessions, MatchSeats seats) : Hub
{
    private static readonly object RoomKey = new();

    public async Task JoinBattle(string battleCode)
    {
        var actor = await RequireSessionAsync();
        var room = await FindRoomAsync(battleCode, actor);
        if (Context.Items.TryGetValue(RoomKey, out var existing) && existing is MatchRoster previous && previous.Id != room.Id)
            throw new HubException("This connection already belongs to another battle.");

        Context.Items[RoomKey] = room;
        await runtime.AttachAsync(room, actor.UserId, Context);
    }

    public async Task<DuelView> RequestSync(string battleCode)
    {
        var actor = await RequireSessionAsync();
        var room = await FindRoomAsync(battleCode, actor);
        VerifyBinding(room);
        return await runtime.SyncAsync(room, actor.UserId, Context);
    }

    public async Task<DuelResult> Execute(DuelCommand command)
    {
        var actor = await RequireSessionAsync();
        if (!Context.Items.TryGetValue(RoomKey, out var item) || item is not MatchRoster joined)
            throw new HubException("Join an authorized battle first.");
        var room = await FindRoomAsync(joined.Code, actor);
        VerifyBinding(room);
        if (command is null) throw new HubException("A duel command is required.");
        return await runtime.ExecuteAsync(room, actor.UserId, Context, command);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(RoomKey, out var item) && item is MatchRoster room)
            await runtime.DetachAsync(room.Id, Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    private async Task<MatchRoster> FindRoomAsync(string? code, SessionIdentity actor) =>
        await seats.FindAsync(MatchSeats.Normalize(code), actor.UserId, Context.ConnectionAborted)
        ?? throw new HubException("Battle is unavailable to this account.");

    private void VerifyBinding(MatchRoster room)
    {
        if (!Context.Items.TryGetValue(RoomKey, out var item) || item is not MatchRoster joined || joined.Id != room.Id)
            throw new HubException("Join an authorized battle first.");
    }

    private async Task<SessionIdentity> RequireSessionAsync()
    {
        var session = await sessions.ValidateAsync(Context.User, Context.ConnectionAborted);
        if (session is not null) return session;
        Context.Abort();
        throw new HubException("Session expired or revoked.");
    }
}
