using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh_Unrestricted;

internal sealed class DatabaseCompatibilityCheck(IDbContextFactory<GameDbContext> contexts,
    IConfiguration configuration, ILogger<DatabaseCompatibilityCheck> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        if (configuration.GetSection("Catalog:OperatorIds").GetChildren().Any())
            logger.LogWarning("Catalog:OperatorIds is retired. Review the previously authorized GUIDs and explicitly set Users.IsAdmin in the intended database.");
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var settings = new SqliteConnectionStringBuilder(db.Database.GetConnectionString())
        {
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        var path = Path.GetFullPath(settings.DataSource);

        InvalidOperationException Incompatible(string detail, Exception? inner = null) =>
            new($"SQLite database '{path}' is incompatible. {detail} " +
                "Check ConnectionStrings:Default and apply EF Core migrations to the intended database before starting.", inner);

        await using var connection = new SqliteConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            db.Database.SetDbConnection(connection);
            var expected = db.Database.GetMigrations().ToArray();
            var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
            if (!expected.SequenceEqual(applied))
            {
                var pending = expected.Except(applied).ToArray();
                var unknown = applied.Except(expected).ToArray();
                throw Incompatible($"Pending migrations: {string.Join(", ", pending.DefaultIfEmpty("none"))}. " +
                    $"Unrecognized migrations: {string.Join(", ", unknown.DefaultIfEmpty("none"))}.");
            }

            var missing = new List<string>();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM pragma_table_xinfo($table)";
            var name = command.Parameters.AddWithValue("$table", "");
            foreach (var table in db.Model.GetRelationalModel().Tables)
            {
                name.Value = table.Name;
                var actual = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                await using var rows = await command.ExecuteReaderAsync(cancellationToken);
                while (await rows.ReadAsync(cancellationToken)) actual.Add(rows.GetString(0));
                if (actual.Count == 0) missing.Add(table.Name);
                else missing.AddRange(table.Columns.Where(column => !actual.Contains(column.Name))
                    .Select(column => $"{table.Name}.{column.Name}"));
            }
            if (missing.Count > 0) throw Incompatible($"Missing tables or columns: {string.Join(", ", missing)}.");

            logger.LogInformation("SQLite database verified at {Path} ({Count} EF Core migrations)", path, applied.Length);
        }
        catch (SqliteException exception)
        {
            throw Incompatible("The database or its schema could not be read.", exception);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
