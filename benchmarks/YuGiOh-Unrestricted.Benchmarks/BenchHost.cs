using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;

namespace YuGiOh.Benchmarks;

internal sealed class BenchHost(string file, bool kestrel = false) : WebApplicationFactory<global::Program>
{
    public string ConnectionString => new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, Pooling = false }.ToString();

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment(kestrel ? "Development" : "Testing").UseStaticWebAssets()
        .ConfigureLogging(logging => logging.ClearProviders())
        .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ConnectionString,
            ["DuelRuntime:RetentionSeconds"] = kestrel ? "8" : "3",
            ["DuelRuntime:SweepSeconds"] = "1",
            ["Logging:LogLevel:Default"] = "None"
        }));

    public GameDbContext Context() => Services.GetRequiredService<IDbContextFactory<GameDbContext>>().CreateDbContext();

    public async Task Migrate()
    {
        await using var db = new GameDbContext(new DbContextOptionsBuilder<GameDbContext>()
            .UseSqlite(ConnectionString).Options);
        await db.Database.MigrateAsync();
    }

    public async Task AddCatalog(int from, int to)
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "INSERT INTO Cards (Id, CardId, Name, Type, Description, ImageUrl) VALUES ($id,$number,$name,$type,$text,'')";
        foreach (var key in new[] { "$id", "$number", "$name", "$type", "$text" }) command.Parameters.AddWithValue(key, "");
        command.Parameters["$text"].Value = new string('x', 320);
        command.Prepare();
        for (var i = from; i <= to; i++)
        {
            command.Parameters["$id"].Value = CatalogId(i);
            command.Parameters["$number"].Value = i;
            command.Parameters["$name"].Value = CatalogName(i);
            command.Parameters["$type"].Value = i % 3;
            await command.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public static Guid CatalogId(int index) => new(index, 0x4400, 0x0700, new byte[8]);
    public static string CatalogName(int index) => $"Synthetic cluster {index % 10} card {index:D6}";
    public static Card ImportCard(int index, int first) => new()
    {
        CardId = first + index - (index % 10 == 9 ? 1 : 0), Name = CatalogName(index),
        Type = (ECardType)(index % 3), Description = new string('a', 120)
    };

    public async Task<string[]> QueryPlan(string sql)
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + sql;
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync()) lines.Add(reader.GetString(3));
        return lines.ToArray();
    }

    public async Task CheckIntegrity()
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        if (!Equals(await command.ExecuteScalarAsync(), "ok")) throw new InvalidOperationException("Synthetic SQLite integrity check failed.");
        command.CommandText = "PRAGMA foreign_key_check";
        await using var reader = await command.ExecuteReaderAsync();
        if (await reader.ReadAsync()) throw new InvalidOperationException("Synthetic SQLite has a foreign key violation.");
    }
}

internal sealed class TransportCount(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private long _received, _sent, _responses;
    public (long Received, long Sent, long Responses) Read() => (Interlocked.Read(ref _received), Interlocked.Read(ref _sent), Interlocked.Read(ref _responses));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not null) Interlocked.Add(ref _sent, (await request.Content.ReadAsByteArrayAsync(cancellationToken)).Length);
        var response = await base.SendAsync(request, cancellationToken);
        if (response.Content is not null && response.StatusCode is not HttpStatusCode.NoContent)
        {
            // Materialize the body that LongPolling will consume anyway. TCP and HTTP headers are excluded.
            var previous = response.Content;
            var bytes = await previous.ReadAsByteArrayAsync(cancellationToken);
            var buffered = new ByteArrayContent(bytes);
            foreach (var header in previous.Headers) buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = buffered;
            previous.Dispose();
            Interlocked.Add(ref _received, bytes.Length);
        }
        Interlocked.Increment(ref _responses);
        return response;
    }
}
