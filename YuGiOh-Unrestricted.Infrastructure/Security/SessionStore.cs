using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Infrastructure.Security;

public sealed class SessionStore(IDbContextFactory<GameDbContext> contexts, TimeProvider clock)
{
    public Task<SessionIdentity?> ValidateAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken = default) =>
        ValidateAsync(principal, adminOnly: false, cancellationToken);

    public Task<SessionIdentity?> ValidateAdminAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken = default) =>
        ValidateAsync(principal, adminOnly: true, cancellationToken);

    private async Task<SessionIdentity?> ValidateAsync(ClaimsPrincipal? principal, bool adminOnly, CancellationToken cancellationToken)
    {
        var userId = SessionIdentity.UserIdFrom(principal);
        if (userId == Guid.Empty || !Guid.TryParse(principal?.FindFirst(SessionIdentity.SessionClaim)?.Value, out var sessionId))
            return null;

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await ActiveSessions(db, userId, sessionId, now)
            .Where(s => !adminOnly || s.User.IsAdmin)
            .Select(s => new SessionIdentity(s.Id, s.UserId, s.User.Nickname, s.ExpiresAtUtc))
            .SingleOrDefaultAsync(cancellationToken);
    }

    internal static IQueryable<UserSession> ActiveSessions(GameDbContext db, Guid userId, Guid sessionId, DateTime now) =>
        db.UserSessions.AsNoTracking().Where(s => s.Id == sessionId && s.UserId == userId && s.ExpiresAtUtc > now &&
            s.RevokedAtUtc == null && !s.User.RequiresPasswordReset && s.CredentialVersion == s.User.CredentialVersion);

    public async Task RevokeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        var userId = SessionIdentity.UserIdFrom(principal);
        if (userId == Guid.Empty || !Guid.TryParse(principal.FindFirst(SessionIdentity.SessionClaim)?.Value, out var sessionId))
            return;

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.UserSessions.Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RevokedAtUtc, now), cancellationToken);
    }
}
