using System.Collections;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh.Benchmarks;

internal static class StabilityServer
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal sealed record Seat(Guid Deck, string Token);
    internal sealed record Pair(string Code, Seat A, Seat B);
    internal sealed record Sample(double CpuMs, long WorkingSetBytes, long ManagedBytes, long AllocatedBytes,
        int Gen0, int Gen1, int Gen2, long ThreadPoolPending, int ThreadPoolThreads, long Sql, double SqlMs,
        long SessionSql, double SessionSqlMs, int Rooms, int Connections, int Queued, int MaxQueued, int HeldGates);

    public static async Task RunAsync(string file)
    {
        if (File.Exists(file)) throw new IOException("The stability server requires a new synthetic SQLite file.");
        await using var host = new BenchHost(file, kestrel: true);
        host.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await host.Migrate();
        await host.AddCatalog(1, 16);
        using var probe = new SqlProbe();
        using var http = host.CreateClient();
        var runtime = host.Services.GetRequiredService<MatchRuntime>();
        var membership = host.Services.GetRequiredService<MatchSeats>();
        var credentials = host.Services.GetRequiredService<GameCredential>();
        var seed = new List<(SessionIdentity Identity, Guid Deck)>();
        await using (var db = host.Context())
        {
            for (var i = 0; i < 100; i++)
            {
                var user = new User { Nickname = $"Synthetic seat {i}" };
                var deck = new Deck { User = user, Name = "Synthetic deck" };
                for (var j = 1; j <= 4; j++) deck.Cards.Add(new() { CardId = BenchHost.CatalogId(j + i % 2 * 4), Count = 3 });
                var session = new UserSession { User = user, CredentialVersion = user.CredentialVersion, ExpiresAtUtc = DateTime.UtcNow.AddHours(4) };
                db.AddRange(deck, session);
                seed.Add((new(session.Id, user.Id, user.Nickname, session.ExpiresAtUtc), deck.Id));
            }
            await db.SaveChangesAsync();
        }
        Reply(new { url = http.BaseAddress!.GetLeftPart(UriPartial.Authority) });
        while (await Console.In.ReadLineAsync() is { } line)
        {
            try
            {
                if (line == "sample") Reply(Capture(runtime, probe));
                else if (line == "verify")
                {
                    await host.CheckIntegrity();
                    Reply(true);
                }
                else if (line.StartsWith("rooms ", StringComparison.Ordinal))
                {
                    var count = int.Parse(line.AsSpan(6), System.Globalization.CultureInfo.InvariantCulture);
                    if (count is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(count));
                    var pairs = new List<Pair>(count);
                    for (var i = 0; i < count; i++)
                    {
                        var a = seed[i * 2];
                        var b = seed[i * 2 + 1];
                        var code = await membership.CreateAsync(a.Identity, CancellationToken.None);
                        if (!await membership.JoinAsync(code, b.Identity, CancellationToken.None))
                            throw new InvalidOperationException("Could not fill synthetic room.");
                        pairs.Add(new(code, await Token(a), await Token(b)));
                    }
                    Reply(pairs);
                }
                else throw new InvalidOperationException("Unknown benchmark command.");
            }
            catch (Exception error) { Reply(new { error = $"{error.GetType().Name}: {error.Message}" }); }
        }
        async Task<Seat> Token((SessionIdentity Identity, Guid Deck) person) => new(person.Deck,
            (await credentials.IssueAsync(person.Identity.CreatePrincipal("Cookies"))) ?? throw new InvalidOperationException("Fixture credential unavailable."));
    }

    private static void Reply(object value) => Console.WriteLine(JsonSerializer.Serialize(value, Json));

    private static readonly FieldInfo Workers = typeof(MatchRuntime).GetField("_workers", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Rooms = typeof(MatchRuntime).GetField("_matches", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Updates = Workers.FieldType.GetGenericArguments()[0].GetField("_updates", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static Sample Capture(MatchRuntime runtime, SqlProbe probe)
    {
        var workers = ((IDictionary)Workers.GetValue(runtime)!).Keys.Cast<object>().ToArray();
        var sizes = workers.Select(worker => ((Channel<DuelView>)Updates.GetValue(worker)!).Reader.Count).ToArray();
        var rooms = ((IDictionary)Rooms.GetValue(runtime)!).Values.Cast<object>().ToArray();
        var occupied = rooms.Count(room =>
        {
            var duel = room.GetType().GetProperty("Duel")!.GetValue(room)!;
            return ((SemaphoreSlim)duel.GetType().GetProperty("Gate")!.GetValue(duel)!).CurrentCount == 0;
        });
        using var process = Process.GetCurrentProcess();
        return new(process.TotalProcessorTime.TotalMilliseconds, process.WorkingSet64, GC.GetTotalMemory(false),
            GC.GetTotalAllocatedBytes(true), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            ThreadPool.PendingWorkItemCount, ThreadPool.ThreadCount, Interlocked.Read(ref probe.Count),
            TimeSpan.FromTicks(Interlocked.Read(ref probe.Ticks)).TotalMilliseconds, Interlocked.Read(ref probe.SessionCount),
            TimeSpan.FromTicks(Interlocked.Read(ref probe.SessionTicks)).TotalMilliseconds, rooms.Length,
            workers.Length, sizes.Sum(), sizes.DefaultIfEmpty(0).Max(), occupied);
    }

    private sealed class SqlProbe : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly IDisposable _all;
        private readonly List<IDisposable> _subscriptions = [];
        public long Count, Ticks, SessionCount, SessionTicks;
        public SqlProbe() => _all = DiagnosticListener.AllListeners.Subscribe(this);
        public void OnNext(DiagnosticListener source)
        {
            if (source.Name != "Microsoft.EntityFrameworkCore") return;
            lock (_subscriptions) _subscriptions.Add(source.Subscribe(this, name => name == RelationalEventId.CommandExecuted.Name));
        }
        public void OnNext(KeyValuePair<string, object?> pair)
        {
            if (pair.Value is not CommandExecutedEventData result) return;
            Interlocked.Increment(ref Count);
            Interlocked.Add(ref Ticks, result.Duration.Ticks);
            if (!result.Command.CommandText.Contains("\"UserSessions\"", StringComparison.Ordinal)) return;
            Interlocked.Increment(ref SessionCount);
            Interlocked.Add(ref SessionTicks, result.Duration.Ticks);
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose()
        {
            _all.Dispose();
            lock (_subscriptions) foreach (var item in _subscriptions) item.Dispose();
        }
    }
}
