using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh.Benchmarks;

internal static class BenchmarkProgram
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static async Task Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "stability-server")
        {
            await StabilityServer.RunAsync(args[1]);
            return;
        }
        if (args.Length > 0 && args[0] == "stability")
        {
            await StabilityRun.RunAsync(args[1..]);
            return;
        }
        if (args.Length is < 2 or > 3) throw new ArgumentException("Usage: <output.json> <baseline|current> [quick|phases|imports]");
        if (args.Length == 3 && args[2] == "imports")
        {
            await RunImports(args[0], args[1]);
            return;
        }
        if (args.Length == 3 && args[2] == "phases")
        {
            var lease = Directory.CreateTempSubdirectory("ygo-phases-");
            var phaseFile = Path.Combine(lease.FullName, "benchmark.sqlite");
            try
            {
                using var phaseMeasurements = new Measurements();
                await using var phaseHost = new BenchHost(phaseFile);
                await phaseHost.Migrate();
                await phaseHost.AddCatalog(1, 30);
                var phaseStart = DateTimeOffset.UtcNow;
                var phases = await new DuelBenchmarks(phaseHost).ObservePhases(phaseMeasurements);
                await phaseHost.CheckIntegrity();
                await File.WriteAllTextAsync(Path.GetFullPath(args[0]), JsonSerializer.Serialize(new
                {
                    stage = args[1], startedUtc = phaseStart, durationSeconds = (DateTimeOffset.UtcNow - phaseStart).TotalSeconds,
                    rooms = 5, repetitions = 1, retainedHistoryExample = 500, retentionSeconds = 3, sweepSeconds = 1,
                    results = phases
                }, Json));
            }
            finally { RemoveWorkspace(lease); }
            return;
        }
        var output = Path.GetFullPath(args[0]);
        var quick = args.Length == 3 && args[2] == "quick";
        var started = DateTimeOffset.UtcNow;
        var timer = Stopwatch.StartNew();
        var repetitions = quick ? 1 : 3;
        var workspace = Directory.CreateTempSubdirectory("ygo-bench-");
        var results = new Dictionary<string, object>();
        var plans = new Dictionary<string, string[]>();
        var inspected = false;
        string sqlite;
        using var measurements = new Measurements();
        try
        {
            var path = Path.Combine(workspace.FullName, "benchmark.sqlite");
            await using var host = new BenchHost(path);
            await host.Migrate();
            results["coldHost"] = new[] { await measurements.Measure(async () =>
            {
                using var browser = host.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
                    { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
                using var response = await browser.GetAsync("/login");
                response.EnsureSuccessStatusCode();
                return new { httpStatus = (int)response.StatusCode };
            }) };
            await using (var connection = new SqliteConnection(host.ConnectionString))
            {
                await connection.OpenAsync();
                sqlite = connection.ServerVersion;
            }
            await using var scope = host.Services.CreateAsyncScope();
            var cards = scope.ServiceProvider.GetRequiredService<ICardService>();
            var decks = scope.ServiceProvider.GetRequiredService<IDeckService>();
            await cards.ImportAsync([new Card { CardId = 900_000, Name = "Warm" }]);

            var catalogStart = 1;
            foreach (var size in quick ? new[] { 1000 } : new[] { 1000, 10000, 20000, 50000 })
            {
                await host.AddCatalog(catalogStart, size);
                catalogStart = size + 1;
                foreach (var (name, type, term) in new (string, ECardType?, string?)[]
                         { ("all", null, null), ("name", null, "cluster 3"), ("type", ECardType.Spell, null), ("combined", ECardType.Trap, "cluster 3") })
                {
                    await Search(cards, type, term);
                    await Repeat($"catalog/{size}/{name}", measurements, results, repetitions, async () =>
                    {
                        int returned = 0;
                        var timings = new List<double>();
                        for (var i = 0; i < 8; i++)
                        {
                            var start = Stopwatch.GetTimestamp();
                            returned = await Search(cards, type, term);
                            timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        }
                        return new { operations = 8, returned, latencyMs = Measurements.Summarize(timings) };
                    });
                }
                await cards.GetCardAsync(BenchHost.CatalogId(7));
                await Repeat($"catalog/{size}/lookup", measurements, results, repetitions, async () =>
                {
                    var returned = 0;
                    var timings = new List<double>();
                    for (var i = 1; i <= 25; i++)
                    {
                        var start = Stopwatch.GetTimestamp();
                        if (await cards.GetCardAsync(BenchHost.CatalogId(i)) is not null) returned++;
                        timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    }
                    return new { operations = 25, returned, latencyMs = Measurements.Summarize(timings) };
                });
                Console.WriteLine($"catalog {size} completed");
            }
            plans["catalogBroad"] = await host.QueryPlan("SELECT Id,Name,Type FROM Cards ORDER BY Name, Id LIMIT 51");
            plans["catalogCombined"] = await host.QueryPlan("SELECT Id,Name,Type FROM Cards WHERE Type=2 AND instr(Name,'cluster 3')>0 ORDER BY Name,Id LIMIT 51");
            plans["cardId"] = await host.QueryPlan("SELECT Id FROM Cards WHERE Id='00000000-0000-0000-0000-000000000001'");
            plans["externalId"] = await host.QueryPlan("SELECT Id FROM Cards WHERE CardId=100 AND CardId>0");
            plans["deckOwner"] = await host.QueryPlan("SELECT Id FROM Decks WHERE UserId='00000000-0000-0000-0000-000000000001' ORDER BY Name");
            plans["composition"] = await host.QueryPlan("SELECT CardId FROM DeckCards WHERE DeckId='00000000-0000-0000-0000-000000000001'");
            plans["nickname"] = await host.QueryPlan("SELECT Id FROM Users WHERE Nickname='Synthetic'");
            plans["session"] = await host.QueryPlan("SELECT s.Id FROM UserSessions s JOIN Users u ON s.UserId=u.Id WHERE s.Id='00000000-0000-0000-0000-000000000001'");
            plans["roster"] = await host.QueryPlan("SELECT p.UserId FROM Matches m JOIN MatchPlayers p ON m.Id=p.MatchId WHERE m.Code='BB0700' ORDER BY p.Seat");

            await MeasureImports(cards, measurements, results, repetitions, quick ? [1000] : [1000, 10000, 20000]);

            await MeasureDecks(host, decks, measurements, results, repetitions);
            foreach (var size in new[] { 100, 500, 1000, 5000, 10000 })
            {
                var (project, _) = DuelBenchmarks.Projection(size);
                project();
                await Repeat($"history/{size}/projection", measurements, results, repetitions, () =>
                {
                    DuelView? snapshot = null;
                    for (var i = 0; i < 200; i++) snapshot = project();
                    return Task.FromResult<object?>(new { operations = 200, logEntriesInUpdate = snapshot!.Log.Length });
                });
                var current = project();
                JsonSerializer.SerializeToUtf8Bytes(current);
                await Repeat($"history/{size}/serialization", measurements, results, repetitions, () =>
                {
                    var bytes = 0;
                    for (var i = 0; i < 30; i++) bytes = JsonSerializer.SerializeToUtf8Bytes(current).Length;
                    return Task.FromResult<object?>(new { operations = 30, jsonBytes = bytes, logEntriesInUpdate = current.Log.Length });
                });
            }

            var warm = new DuelBenchmarks(host);
            await warm.Run(1, 0, false);
            foreach (var level in quick ? new[] { 1 } : new[] { 1, 5, 10, 25, 50, 100 })
            {
                await Repeat($"load/{level}/burst", measurements, results, repetitions, async () => await new DuelBenchmarks(host).Run(level, 0, false));
                Console.WriteLine($"load {level} completed");
                var latest = ((List<object>)results[$"load/{level}/burst"]).Select(sample => JsonSerializer.SerializeToElement(sample, Json)).ToArray();
                if (latest.Any(item => item.GetProperty("workingSetBytes").GetInt64() > 1_400_000_000 ||
                        item.GetProperty("result").GetProperty("failures").GetInt64() > 0 ||
                        item.GetProperty("result").GetProperty("invocationMs").TryGetProperty("p95", out var p95) &&
                        p95.ValueKind == JsonValueKind.Number && p95.GetDouble() > 2000)) break;
                await Task.Delay(3300);
            }
            if (!quick)
            {
                await Repeat("load/5/moderate", measurements, results, repetitions, async () => await new DuelBenchmarks(host).Run(5, 100, false));
                await Repeat("load/5/interruptions", measurements, results, repetitions, async () => await new DuelBenchmarks(host).Run(5, 100, true));
                await Repeat("load/1/light", measurements, results, repetitions, async () => await new DuelBenchmarks(host).Run(1, 600, false));
                await Task.Delay(5000);
                var counters = new DuelBenchmarks(host);
                var stress = new List<object>();
                var elapsed = Stopwatch.StartNew();
                for (var i = 0; i < 8; i++)
                {
                    var sample = await measurements.Measure(async () => await new DuelBenchmarks(host).Run(5, 75, true));
                    var active = counters.RuntimeCounts();
                    stress.Add(new { cycle = i + 1, elapsedMs = elapsed.Elapsed.TotalMilliseconds, sample, retainedRooms = active.Rooms, deliveryWorkers = active.Workers });
                    await Task.Delay(3300);
                }
                await Task.Delay(4500);
                var after = counters.RuntimeCounts();
                results["churn"] = new { durationMs = elapsed.Elapsed.TotalMilliseconds, cycles = stress, afterRooms = after.Rooms, afterWorkers = after.Workers,
                    stabilization = await measurements.Measure(() => Task.FromResult<object?>(null)) };
            }
            await host.CheckIntegrity();
            inspected = true;
        }
        finally { RemoveWorkspace(workspace); }

        var report = new
        {
            stage = args[1], startedUtc = started, durationSeconds = timer.Elapsed.TotalSeconds, repetitions, quick,
            environment = new { os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                logicalProcessors = Environment.ProcessorCount, runtime = RuntimeInformation.FrameworkDescription, efCore = typeof(DbContext).Assembly.GetName().Version!.ToString(), sqlite,
                host = "WebApplicationFactory/TestServer, Release, process includes clients", transport = "SignalR JSON LongPolling", logging = "None", retentionSeconds = 3, sweepSeconds = 1 },
            integrityCheckPassed = inspected, plans, results
        };
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, Json));
    }

    private static void RemoveWorkspace(DirectoryInfo workspace)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            File.Delete(Path.Combine(workspace.FullName, "benchmark.sqlite" + suffix));
        workspace.Delete();
    }

    private static async Task RunImports(string output, string stage)
    {
        const int repetitions = 3;
        const int catalog = 50000;
        var startedUtc = DateTimeOffset.UtcNow;
        var workspace = Directory.CreateTempSubdirectory("ygo-imports-");
        var results = new Dictionary<string, object>();
        try
        {
            using var measurements = new Measurements();
            await using var host = new BenchHost(Path.Combine(workspace.FullName, "benchmark.sqlite"));
            await host.Migrate();
            await using var scope = host.Services.CreateAsyncScope();
            var cards = scope.ServiceProvider.GetRequiredService<ICardService>();
            await cards.ImportAsync([new Card { CardId = 900_000, Name = "Warm" }]);
            await host.AddCatalog(1, catalog);
            await MeasureImports(cards, measurements, results, repetitions, [1000, 10000, 20000]);
            await host.CheckIntegrity();
        }
        finally { RemoveWorkspace(workspace); }
        await File.WriteAllTextAsync(Path.GetFullPath(output), JsonSerializer.Serialize(new
        {
            stage, startedUtc, durationSeconds = (DateTimeOffset.UtcNow - startedUtc).TotalSeconds,
            repetitions, catalog, integrityCheckPassed = true, results
        }, Json));
    }

    private static async Task MeasureImports(ICardService cards, Measurements measurements, Dictionary<string, object> results,
        int repetitions, int[] sizes)
    {
        var first = 200_000;
        foreach (var size in sizes)
        {
            var writes = new List<object>();
            var reimports = new List<object>();
            var parses = new List<object>();
            for (var i = 0; i < repetitions; i++)
            {
                var external = first;
                var data = Enumerable.Range(0, size).Select(index => BenchHost.ImportCard(index, external)).ToArray();
                var payload = JsonSerializer.SerializeToUtf8Bytes(new { data = data.Select(card => new { id = card.CardId, name = card.Name, desc = card.Description, type = "Synthetic Monster" }) });
                parses.Add(await measurements.Measure(() =>
                {
                    using var document = JsonDocument.Parse(payload);
                    return Task.FromResult<object?>(new { fileBytes = payload.Length, count = document.RootElement.GetProperty("data").GetArrayLength() });
                }));
                writes.Add(await measurements.Measure(async () => new { operations = size, inserted = await cards.ImportAsync(data) }));
                var copy = Enumerable.Range(0, size).Select(index => BenchHost.ImportCard(index, external)).ToArray();
                reimports.Add(await measurements.Measure(async () => new { operations = size, inserted = await cards.ImportAsync(copy) }));
                first += size + 1;
            }
            results[$"import/{size}/parseMicro"] = parses;
            results[$"import/{size}/write"] = writes;
            results[$"import/{size}/reimport"] = reimports;
            Console.WriteLine($"import {size} completed");
        }
    }

    private static async Task Repeat(string name, Measurements m, Dictionary<string, object> results, int count, Func<Task<object?>> work)
    {
        var samples = new List<object>();
        for (var i = 0; i < count; i++) samples.Add(await m.Measure(work));
        results.Add(name, samples);
    }

    private static async Task<int> Search(ICardService service, ECardType? type, string? term)
    {
        if (typeof(ICardService).GetMethod("SearchPageAsync") is not { } paged) return (await service.SearchAsync(type, term)).Count;
        var task = (Task)paged.Invoke(service, [type, term, 0, CancellationToken.None])!;
        await task;
        var page = task.GetType().GetProperty("Result")!.GetValue(task)!;
        return ((ICollection)page.GetType().GetProperty("Items")!.GetValue(page)!).Count;
    }

    private static async Task MeasureDecks(BenchHost host, IDeckService decks, Measurements m, Dictionary<string, object> results, int repetitions)
    {
        await using var db = host.Context();
        var user = new User { Nickname = "Deck measurement" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var deck = await decks.CreateDeckAsync(user.Id, "Synthetic deck");
        for (var i = 1; i <= 12; i++) for (var j = 0; j < 3; j++) await decks.AddCopyAsync(user.Id, deck.Id, BenchHost.CatalogId(i));
        var summary = typeof(IDeckService).GetMethod("ListSummariesAsync");
        await Repeat("decks/list", m, results, repetitions, async () =>
        {
            for (var i = 0; i < 30; i++)
                if (summary is null) await decks.GetUserDecksAsync(user.Id);
                else await (Task)summary.Invoke(decks, [user.Id, CancellationToken.None])!;
            return new { operations = 30, cards = 36 };
        });
        await Repeat("decks/compose-select-edit", m, results, repetitions, async () =>
        {
            for (var i = 0; i < 8; i++)
            {
                await decks.GetDeckAsync(user.Id, deck.Id);
                await decks.GetDeckForDuelAsync(user.Id, deck.Id, CancellationToken.None);
                await decks.AddCopyAsync(user.Id, deck.Id, BenchHost.CatalogId(13));
                await decks.RemoveCopyAsync(user.Id, deck.Id, BenchHost.CatalogId(13));
                await decks.RenameDeckAsync(user.Id, deck.Id, "Synthetic deck");
            }
            return new { operations = 40, cards = 36 };
        });
    }
}
