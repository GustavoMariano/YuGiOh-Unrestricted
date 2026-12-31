using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Infrastructure.Data;
public class GameDbContext : DbContext
{
    public GameDbContext(DbContextOptions<GameDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<Deck> Decks => Set<Deck>();
    public DbSet<DeckCard> DeckCards => Set<DeckCard>();
    public DbSet<Match> Matches => Set<Match>();
    public DbSet<MatchPlayer> MatchPlayers => Set<MatchPlayer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        const string emptyId = "'00000000-0000-0000-0000-000000000000'";
        var user = modelBuilder.Entity<User>();
        user.HasIndex(u => u.Nickname).IsUnique();
        user.Property(u => u.IsAdmin).HasDefaultValue(false);
        user.Property(u => u.CredentialVersion).IsConcurrencyToken();
        user.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Users_Id", $"{GuidFormat("Id")} AND Id <> {emptyId}");
            t.HasCheckConstraint("CK_Users_Nickname", "length(trim(Nickname)) > 0");
            t.HasCheckConstraint("CK_Users_Credential", $"RequiresPasswordReset IN (0, 1) AND {GuidFormat("CredentialVersion")} " +
                $"AND (RequiresPasswordReset = 1 OR CredentialVersion <> {emptyId})");
        });

        var session = modelBuilder.Entity<UserSession>();
        session.HasIndex(s => s.ExpiresAtUtc);
        session.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        session.ToTable(t =>
        {
            t.HasCheckConstraint("CK_UserSessions_Id", $"{GuidFormat("Id")} AND Id <> {emptyId}");
            t.HasCheckConstraint("CK_UserSessions_CredentialVersion", $"{GuidFormat("CredentialVersion")} AND CredentialVersion <> {emptyId}");
            t.HasCheckConstraint("CK_UserSessions_Dates", $"{SessionDateFormat("ExpiresAtUtc")} AND (RevokedAtUtc IS NULL OR ({SessionDateFormat("RevokedAtUtc")}))");
        });

        var card = modelBuilder.Entity<Card>();
        card.Property(c => c.HasEffect).HasDefaultValue(false);
        card.HasIndex(c => c.CardId).IsUnique().HasFilter("CardId > 0");
        card.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Cards_CardId", "typeof(CardId) = 'integer' AND CardId BETWEEN 0 AND 2147483647");
            t.HasCheckConstraint("CK_Cards_Type", "Type IN (0, 1, 2)");
        });

        modelBuilder.Entity<Deck>().HasOne(d => d.User).WithMany(u => u.Decks).HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        var entry = modelBuilder.Entity<DeckCard>();
        entry.HasOne(dc => dc.Card).WithMany().HasForeignKey(dc => dc.CardId).OnDelete(DeleteBehavior.Restrict);
        entry.HasOne(dc => dc.Deck).WithMany(d => d.Cards).HasForeignKey(dc => dc.DeckId).OnDelete(DeleteBehavior.Cascade);
        entry.Property(dc => dc.IsExtra).HasDefaultValue(false);
        entry.HasIndex(dc => new { dc.DeckId, dc.CardId, dc.IsExtra }).IsUnique();
        entry.ToTable(t => t.HasCheckConstraint("CK_DeckCards_Count", "typeof(Count) = 'integer' AND Count BETWEEN 1 AND 2147483647"));

        var match = modelBuilder.Entity<Match>();
        match.Property(m => m.RuntimeStatus).HasDefaultValue(MatchRuntimeStatus.Unknown);
        match.HasIndex(m => m.Code).IsUnique();
        match.ToTable(t => t.HasCheckConstraint("CK_Matches_Code", "length(Code) = 6 AND length(CAST(Code AS BLOB)) = 6 AND Code NOT GLOB '*[^0-9A-F]*'"));
        match.HasMany(m => m.Players).WithOne().HasForeignKey(p => p.MatchId).OnDelete(DeleteBehavior.Cascade);

        var participant = modelBuilder.Entity<MatchPlayer>();
        participant.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        participant.HasIndex(p => new { p.MatchId, p.UserId }).IsUnique();
        participant.HasIndex(p => new { p.MatchId, p.Seat }).IsUnique();
        participant.ToTable(t => t.HasCheckConstraint("CK_MatchPlayers_Seat", "Seat IN (1, 2)"));
    }

    private static string GuidFormat(string column) =>
        $"length(CAST({column} AS BLOB)) = 36 AND substr({column}, 9, 1) = '-' AND substr({column}, 14, 1) = '-' " +
        $"AND substr({column}, 19, 1) = '-' AND substr({column}, 24, 1) = '-' " +
        $"AND length(replace({column}, '-', '')) = 32 AND replace({column}, '-', '') NOT GLOB '*[^0-9A-F]*'";

    private static string SessionDateFormat(string column) =>
        $"length({column}) = length(CAST({column} AS BLOB)) " +
        $"AND strftime('%Y-%m-%d %H:%M:%S', substr({column}, 1, 19)) IS substr({column}, 1, 19) " +
        $"AND substr({column}, 12, 2) < '24' AND (length({column}) = 19 OR (length({column}) BETWEEN 21 AND 27 " +
        $"AND substr({column}, 20, 1) = '.' AND substr({column}, 21) NOT GLOB '*[^0-9]*'))";
}
