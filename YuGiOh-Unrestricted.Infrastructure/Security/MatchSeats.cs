using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted.Infrastructure.Security;

public sealed record MatchSeat(Guid UserId, string Nickname);
public sealed record MatchRoster(Guid Id, string Code, MatchSeat[] Seats);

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
                INSERT INTO Matches (Id, Code, Turn)
                SELECT {matchId}, {code}, 1 WHERE NOT EXISTS (SELECT 1 FROM Matches WHERE Code = {code})
                """, cancellationToken);
            if (inserted == 0) continue;

            db.MatchPlayers.Add(new MatchPlayer { MatchId = matchId, UserId = actor.UserId, Nickname = actor.Nickname });
            await db.SaveChangesAsync(cancellationToken);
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
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Nickname)
            SELECT {Guid.NewGuid()}, m.Id, {actor.UserId}, {actor.Nickname}
            FROM Matches AS m
            WHERE m.Code = {code} AND (SELECT COUNT(*) FROM Matches WHERE Code = {code}) = 1
            AND (SELECT COUNT(*) FROM MatchPlayers WHERE MatchId = m.Id) = 1
            AND EXISTS (SELECT 1 FROM MatchPlayers AS p INNER JOIN Users AS u ON u.Id = p.UserId
                        WHERE p.MatchId = m.Id AND p.UserId <> {actor.UserId})
            """, cancellationToken);
        return await FindAsync(code, actor.UserId, cancellationToken) is not null;
    }

    public async Task<MatchRoster?> FindAsync(string code, Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || !IsCode(code)) return null;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var matches = await db.Matches.AsNoTracking().Where(m => m.Code == code).OrderBy(m => m.Id).Take(2)
            .Include(m => m.Players).ToListAsync(cancellationToken);
        if (matches is not [var match] || match.Players.Count is < 1 or > 2) return null;

        var ids = match.Players.Select(p => p.UserId).ToArray();
        if (!ids.Contains(userId) || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length) return null;
        var seats = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new MatchSeat(u.Id, u.Nickname))
            .ToArrayAsync(cancellationToken);
        return seats.Length == ids.Length ? new MatchRoster(match.Id, match.Code, seats) : null;
    }
}
