using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Infrastructure.Security;

public sealed record MatchSeat(Guid UserId, string Nickname, int Number);
public sealed record MatchRoster(Guid Id, string Code, MatchSeat[] Seats, MatchRuntimeStatus Status = MatchRuntimeStatus.Waiting);

public sealed class MatchSeats(IDbContextFactory<GameDbContext> contexts)
{
    public static string Normalize(string? code) => code?.Trim().ToUpperInvariant() ?? "";

    private static bool IsCode(string code) => code.Length == 6 && code.All(Uri.IsHexDigit);

    public async Task<string> CreateAsync(SessionIdentity actor, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        while (true)
        {
            var matchId = Guid.NewGuid();
            var code = matchId.ToString("N")[..6].ToUpperInvariant();
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Matches (Id, Code, Turn, RuntimeStatus) VALUES ({matchId}, {code}, 1, {(int)MatchRuntimeStatus.Waiting})
                ON CONFLICT (Code) DO NOTHING
                """, cancellationToken);
            if (inserted == 0) continue;

            db.MatchPlayers.Add(new MatchPlayer { MatchId = matchId, UserId = actor.UserId, Nickname = actor.Nickname, Seat = 1 });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 787 })
            {
                throw new MatchUnavailableException();
            }
            await tx.CommitAsync(cancellationToken);
            return code;
        }
    }

    public async Task<bool> JoinAsync(string code, SessionIdentity actor, CancellationToken cancellationToken)
    {
        if (!IsCode(code)) return false;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // SQLite serializes writes. Capacity and duplicate checks are part of the same statement as the insert.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Nickname, Seat)
            SELECT {Guid.NewGuid()}, m.Id, u.Id, u.Nickname, 3 - p.Seat
            FROM Matches AS m JOIN MatchPlayers AS p ON p.MatchId = m.Id
            JOIN Users AS u ON u.Id = {actor.UserId}
            WHERE m.Code = {code} AND p.UserId <> u.Id AND m.RuntimeStatus = {(int)MatchRuntimeStatus.Waiting}
            AND (SELECT COUNT(*) FROM MatchPlayers WHERE MatchId = m.Id) = 1
            """, cancellationToken);
        return await FindAsync(code, actor.UserId, cancellationToken) is not null;
    }

    public async Task<MatchRoster?> FindAsync(string code, Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsCode(code)) return null;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Matches.AsNoTracking().Where(m => m.Code == code && m.Players.Any(p => p.UserId == userId))
            .Select(m => new MatchRoster(m.Id, m.Code, m.Players.OrderBy(p => p.Seat)
                .Select(p => new MatchSeat(p.UserId, p.User.Nickname, p.Seat)).ToArray(), m.RuntimeStatus))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<MatchRuntimeStatus?> GetStatusAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Matches.Where(m => m.Id == id).Select(m => (MatchRuntimeStatus?)m.RuntimeStatus)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryTransitionAsync(Guid id, MatchRuntimeStatus expected, MatchRuntimeStatus next, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Matches.Where(m => m.Id == id && m.RuntimeStatus == expected)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.RuntimeStatus, next), cancellationToken) == 1;
    }
}

public sealed class MatchUnavailableException() : InvalidOperationException("Battle is unavailable.");
