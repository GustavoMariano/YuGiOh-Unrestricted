using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Security;

public sealed class AccountService(
    IDbContextFactory<GameDbContext> contexts, IPasswordHasher<User> hasher,
    TimeProvider clock, IOptions<SessionOptions> options)
{
    private readonly string _dummyHash = hasher.HashPassword(new User(), Guid.NewGuid().ToString("N"));

    public static bool IsNicknameValid(string nickname) => nickname.Length is >= 3 and <= 32 &&
        nickname == nickname.Trim() && !nickname.Any(char.IsControl);

    public static bool IsPasswordValid(string password) => password.EnumerateRunes().Count() is >= 15 and <= 128;

    public async Task<bool> RegisterAsync(string nickname, string password, CancellationToken cancellationToken)
    {
        if (!IsNicknameValid(nickname) || !IsPasswordValid(password))
            return false;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = new User { Nickname = nickname };
        user.PasswordHash = hasher.HashPassword(user, password);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users (Id, Nickname, PasswordHash, RequiresPasswordReset, CredentialVersion)
            VALUES ({user.Id}, {user.Nickname}, {user.PasswordHash}, {false}, {user.CredentialVersion})
            ON CONFLICT (Nickname) DO NOTHING
            """, cancellationToken);
        return inserted == 1;
    }

    public async Task<SessionIdentity?> LoginAsync(string nickname, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(nickname) || !IsPasswordValid(password))
            return null;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Nickname == nickname, cancellationToken);
        if (user is null || user.RequiresPasswordReset)
        {
            hasher.VerifyHashedPassword(new User(), _dummyHash, password);
            return null;
        }

        PasswordVerificationResult verification;
        try
        {
            verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        }
        catch (FormatException)
        {
            return null;
        }
        if (verification == PasswordVerificationResult.Failed)
            return null;
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, password);

        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.Users.AnyAsync(u => u.Id == user.Id && !u.RequiresPasswordReset &&
                u.CredentialVersion == user.CredentialVersion, cancellationToken)) return null;

        await db.UserSessions.Where(s => s.ExpiresAtUtc <= now).ExecuteDeleteAsync(cancellationToken);
        var session = new UserSession
        {
            UserId = user.Id,
            CredentialVersion = user.CredentialVersion,
            ExpiresAtUtc = now.AddMinutes(options.Value.LifetimeMinutes)
        };
        db.UserSessions.Add(session);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return null;
        }
        return new SessionIdentity(session.Id, user.Id, user.Nickname, session.ExpiresAtUtc);
    }

    public async Task<bool> ResetPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken)
    {
        if (!IsPasswordValid(newPassword))
            return false;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.FindAsync([userId], cancellationToken);
        if (user is null)
            return false;

        user.PasswordHash = hasher.HashPassword(user, newPassword);
        user.RequiresPasswordReset = false;
        user.CredentialVersion = Guid.NewGuid();
        // The version change invalidates all prior tickets, including a login racing with recovery.
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException) { return false; }
    }
}
