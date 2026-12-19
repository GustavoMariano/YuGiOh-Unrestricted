using Microsoft.AspNetCore.SignalR;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Hubs;

public sealed class GameHub(IMatchRuntime runtime, SessionStore sessions, MatchSeats seats) : Hub
{
    private static readonly object RoomKey = new();
    private sealed record Binding(Guid RoomId, string Code, long Generation);

    public Task<DuelView> JoinBattle(string battleCode) => BindAsync(battleCode, null);

    public Task<DuelView> ResumeBattle(string battleCode, long generation) => BindAsync(battleCode, generation);

    private async Task<DuelView> BindAsync(string battleCode, long? generation)
    {
        var actor = await RequireSessionAsync();
        var room = await FindRoomAsync(battleCode, actor);
        if (Context.Items.TryGetValue(RoomKey, out var existing) && existing is Binding previous)
        {
            if (previous.RoomId != room.Id) throw new HubException("This connection already belongs to another battle.");
            generation ??= previous.Generation;
        }

        var view = await runtime.AttachAsync(room, actor.UserId, Context, generation);
        Context.Items[RoomKey] = new Binding(room.Id, room.Code, view.Generation);
        return view;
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
        if (!Context.Items.TryGetValue(RoomKey, out var item) || item is not Binding joined)
            throw new HubException("Join an authorized battle first.");
        var room = await FindRoomAsync(joined.Code, actor);
        VerifyBinding(room);
        if (command is null) throw new HubException("A duel command is required.");
        return await runtime.ExecuteAsync(room, actor.UserId, Context, command);
    }

    public async Task<DuelLogRange> ReadLog(long after)
    {
        var actor = await RequireSessionAsync();
        if (!Context.Items.TryGetValue(RoomKey, out var item) || item is not Binding joined)
            throw new HubException("Join an authorized battle first.");
        var room = await FindRoomAsync(joined.Code, actor);
        VerifyBinding(room);
        return await runtime.ReadLogAsync(room, actor.UserId, Context, after);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(RoomKey, out var item) && item is Binding room)
            await runtime.DetachAsync(room.RoomId, Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    private async Task<MatchRoster> FindRoomAsync(string? code, SessionIdentity actor) =>
        await seats.FindAsync(MatchSeats.Normalize(code), actor.UserId, Context.ConnectionAborted)
        ?? throw new HubException("Battle is unavailable to this account.");

    private void VerifyBinding(MatchRoster room)
    {
        if (!Context.Items.TryGetValue(RoomKey, out var item) || item is not Binding joined || joined.RoomId != room.Id)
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
