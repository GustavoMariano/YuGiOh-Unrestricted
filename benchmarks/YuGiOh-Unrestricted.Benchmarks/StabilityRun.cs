using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using YuGiOh_Unrestricted.Core.Models;
using static YuGiOh.Benchmarks.StabilityServer;

namespace YuGiOh.Benchmarks;

internal static class StabilityRun
{
    private sealed class Server : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly SemaphoreSlim _pipe = new(1);
        public Uri Url { get; }
        public Server(string database)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
            };
            foreach (var arg in new[] { typeof(StabilityRun).Assembly.Location, "stability-server", database }) start.ArgumentList.Add(arg);
            _process = Process.Start(start)!;
            try
            {
                using var hello = JsonDocument.Parse(_process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult()!);
                Url = new(hello.RootElement.GetProperty("url").GetString()!);
            }
            catch { _process.StandardInput.Close(); _process.Dispose(); throw; }
        }

        public async Task<T> Request<T>(string request)
        {
            await _pipe.WaitAsync();
            try
            {
                await _process.StandardInput.WriteLineAsync(request);
                await _process.StandardInput.FlushAsync();
                using var packet = JsonDocument.Parse((await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(45)))!);
                if (packet.RootElement.ValueKind == JsonValueKind.Object && packet.RootElement.TryGetProperty("error", out var error))
                    throw new InvalidOperationException(error.GetString());
                return packet.RootElement.Deserialize<T>(Json)!;
            }
            finally { _pipe.Release(); }
        }
        public async ValueTask DisposeAsync()
        {
            _process.StandardInput.Close();
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
            catch (TimeoutException) { _process.Kill(); await _process.WaitForExitAsync(); }
            _process.Dispose();
            _pipe.Dispose();
        }
    }

    private sealed class Wire(HubConnection connection) : IAsyncDisposable
    {
        public HubConnection Hub { get; } = connection;
        public long Next { get; set; } = 1;
        public long Revision = -1;
        public long Regressions;
        public readonly Channel<DuelView> Feed = Channel.CreateBounded<DuelView>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        public ValueTask DisposeAsync() => Hub.DisposeAsync();
    }

    private sealed record Room(Pair Fixture, Wire A, Wire B, long GenerationB) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await A.DisposeAsync(); await B.DisposeAsync(); }
    }
    private sealed class Stats
    {
        public readonly ConcurrentBag<double> Invocations = [], Deliveries = [], Syncs = [], Reconnects = [];
        public readonly ConcurrentQueue<string> Failures = new();
        public readonly ConcurrentBag<long> Histories = [];
        public long PushBytes, PushCount, SentJsonBytes, PollBytes, Completed;
    }

    public static async Task RunAsync(string[] args)
    {
        if (args.Length is < 2 or > 3) throw new ArgumentException("stability <output.json> <suite|soak|quick> [minutes]");
        var output = Path.GetFullPath(args[0]);
        var mode = args[1];
        var directory = Directory.CreateTempSubdirectory("ygo-stability-");
        var startedUtc = DateTimeOffset.UtcNow;
        var all = Stopwatch.StartNew();
        var rows = new List<object>();
        try
        {
            await using var server = new Server(Path.Combine(directory.FullName, "synthetic.sqlite"));
            var initial = await server.Request<Sample>("sample");
            async Task Add(string name, int rooms, int pace, HttpTransportType transport, bool interrupts = false, bool slow = false, int history = 0)
            {
                var entry = await Measure(server, name, rooms, pace, transport, interrupts, slow, history);
                rows.Add(entry);
                await File.AppendAllTextAsync(output + ".progress.jsonl", JsonSerializer.Serialize(entry, Json) + Environment.NewLine);
                Console.WriteLine($"{name} completed {entry.Completed}/{rooms}, failures {entry.Errors.Length}, active {entry.ActiveMs:F0} ms");
            }

            if (mode == "soak")
            {
                var target = TimeSpan.FromMinutes(args.Length == 3 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 30);
                var elapsed = Stopwatch.StartNew();
                for (var wave = 1; elapsed.Elapsed < target; wave++)
                {
                    await Add($"soak/{wave:D3}", 25, 300, HttpTransportType.WebSockets, true, history: wave % 5 == 1 ? 160 : 0);
                    await Task.Delay(2200);
                }
            }
            else if (mode == "quick")
            {
                await Add("quick/ws", 2, 40, HttpTransportType.WebSockets, true);
                await Add("quick/polling", 2, 40, HttpTransportType.LongPolling);
                await Add("quick/slow", 2, 40, HttpTransportType.WebSockets, slow: true);
            }
            else if (mode == "suite")
            {
                await Add("warmup", 1, 0, HttpTransportType.WebSockets);
                foreach (var level in new[] { 1, 5, 10, 20, 25, 30, 50 })
                {
                    for (var iteration = 1; iteration <= 3; iteration++)
                        await Add($"ws/{level}/{(level == 50 ? "burst" : "moderate")}/{iteration}", level, level == 50 ? 0 : 300,
                            HttpTransportType.WebSockets, interrupts: level is 25 or 30);
                    var last = rows.TakeLast(3).Cast<Result>();
                    if (last.Any(row => row.Errors.Length > 0 || row.ServerPeak.WorkingSetBytes > 1_400_000_000 ||
                        row.CommandP95Ms is > 2000)) break;
                }
                for (var i = 1; i <= 3; i++)
                {
                    await Add($"ws/5/light/{i}", 5, 800, HttpTransportType.WebSockets);
                    await Add($"ws/25/burst/{i}", 25, 0, HttpTransportType.WebSockets);
                    await Add($"poll/25/burst/{i}", 25, 0, HttpTransportType.LongPolling);
                    await Add($"ws/5/slow/{i}", 5, 300, HttpTransportType.WebSockets, slow: true);
                }
            }
            else throw new ArgumentException("Unknown stability mode.");

            var cooldown = await server.Request<Sample>("sample");
            var after = cooldown;
            for (var i = 0; i < 20 && (after.Rooms != 0 || after.Connections != 0); i++)
            {
                await Task.Delay(600);
                after = await server.Request<Sample>("sample");
            }
            await Task.Delay(10000);
            var stabilized = await server.Request<Sample>("sample");
            var integrity = await server.Request<bool>("verify");
            await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
            {
                startedUtc, durationSeconds = all.Elapsed.TotalSeconds, mode, runtime = Environment.Version.ToString(),
                logicalProcessors = Environment.ProcessorCount, server = "Kestrel HTTP loopback in a separate process",
                retentionSeconds = 8, sweepSeconds = 1, initial, cooldown, afterExpiry = after, stabilized, integrity, rows
            }, new JsonSerializerOptions(Json) { WriteIndented = true }));
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed record Result(string Name, DateTimeOffset StartedUtc, int Rooms, int Connections, string Transport, int PaceMs, bool Interrupt,
        double SetupMs, double ActiveMs, long Commands, long Completed, double CommandsPerSecond, double? CommandP95Ms,
        object CommandsMs, object ActionToUpdateMs, object SyncMs, object ReconnectMs, string[] Errors,
        long PushMessages, long PushJsonBytes, long CommandJsonBytes, long PollResponseBytes, long MaxHistory, object Client,
        Sample ServerStart, Sample ServerEnd, Sample ServerPeak, object? SlowLink);

    private static async Task<Result> Measure(Server server, string name, int count, int pace, HttpTransportType transport,
        bool interrupts, bool slow, int history)
    {
        var stats = new Stats();
        var restricted = slow ? new Stats() : null;
        var startedUtc = DateTimeOffset.UtcNow;
        var setup = Stopwatch.StartNew();
        var fixtures = await server.Request<Pair[]>($"rooms {count}");
        var rooms = new List<Room>();
        await using var proxy = slow ? new SlowLink(server.Url.Port) : null;
        try
        {
            for (var i = 0; i < count; i += 4)
            {
                var starts = Enumerable.Range(i, Math.Min(count - i, 4)).Select(index =>
                    Open(server.Url, fixtures[index], transport, stats, index == 0 ? proxy?.Url : null)).ToArray();
                try { await Task.WhenAll(starts); }
                finally { rooms.AddRange(starts.Where(task => task.IsCompletedSuccessfully).Select(task => task.Result)); }
            }
            var setupMs = setup.Elapsed.TotalMilliseconds;
            var initial = await server.Request<Sample>("sample");
            var samples = new List<Sample> { initial };
            using var monitorStop = new CancellationTokenSource();
            var monitor = Monitor();
            var clientStart = ClientSample();
            var markPush = (stats.PushCount, stats.PushBytes, stats.PollBytes, stats.SentJsonBytes);
            var timer = Stopwatch.StartNew();
            proxy?.Throttle();
            await Task.WhenAll(rooms.Select(async (room, index) =>
            {
                try
                {
                    if (index == 0 && proxy is not null) await SlowRoom(room, proxy, server.Url, transport, restricted!);
                    else await Play(room, pace, interrupts && index % 5 == 0, index == 0 ? history : 0, server.Url, transport, stats);
                    Interlocked.Increment(ref stats.Completed);
                }
                catch (Exception error) { stats.Failures.Enqueue($"room {index + 1}: {error.GetType().Name}: {error.Message.Split('\n')[0]}"); }
            }));
            timer.Stop();
            await monitorStop.CancelAsync();
            await monitor;
            var clientEnd = ClientSample();
            var serverEnd = await server.Request<Sample>("sample");
            samples.Add(serverEnd);
            var peak = serverEnd with
            {
                WorkingSetBytes = samples.Max(s => s.WorkingSetBytes), ManagedBytes = samples.Max(s => s.ManagedBytes),
                Connections = samples.Max(s => s.Connections), Rooms = samples.Max(s => s.Rooms), Queued = samples.Max(s => s.Queued),
                MaxQueued = samples.Max(s => s.MaxQueued), ThreadPoolPending = samples.Max(s => s.ThreadPoolPending),
                ThreadPoolThreads = samples.Max(s => s.ThreadPoolThreads), HeldGates = samples.Max(s => s.HeldGates)
            };
            var invocations = stats.Invocations.Concat(restricted?.Invocations ?? []).Order().ToArray();
            return new(name, startedUtc, count, count * 2, transport.ToString(), pace, interrupts, setupMs, timer.Elapsed.TotalMilliseconds,
                invocations.Length, stats.Completed, invocations.Length / timer.Elapsed.TotalSeconds, invocations.Length >= 20 ? invocations[(int)Math.Ceiling(invocations.Length * .95) - 1] : null,
                Measurements.Summarize(invocations), Measurements.Summarize(stats.Deliveries), Measurements.Summarize(stats.Syncs.Concat(restricted?.Syncs ?? [])),
                Measurements.Summarize(stats.Reconnects.Concat(restricted?.Reconnects ?? [])), stats.Failures.ToArray(), stats.PushCount - markPush.PushCount, stats.PushBytes - markPush.PushBytes,
                stats.SentJsonBytes - markPush.SentJsonBytes + (restricted?.SentJsonBytes ?? 0), stats.PollBytes - markPush.PollBytes,
                stats.Histories.Concat(restricted?.Histories ?? []).DefaultIfEmpty(0).Max(),
                new { cpuMs = clientEnd.Cpu - clientStart.Cpu, workingSetBytes = clientEnd.Working, managedBytes = clientEnd.Heap,
                    allocatedBytes = clientEnd.Allocated - clientStart.Allocated },
                initial, serverEnd, peak, proxy is null ? null : new
                {
                    wire = proxy.Snapshot(), fastOpponentCommandsMs = Measurements.Summarize(restricted!.Invocations),
                    otherRoomsCommandsMs = Measurements.Summarize(stats.Invocations), recovered = restricted.Histories.Count == 1
                });

            async Task Monitor()
            {
                try
                {
                    while (true)
                    {
                        await Task.Delay(600, monitorStop.Token);
                        samples.Add(await server.Request<Sample>("sample"));
                    }
                }
                catch (OperationCanceledException) when (monitorStop.IsCancellationRequested) { }
            }
        }
        finally { await Task.WhenAll(rooms.Select(room => room.DisposeAsync().AsTask())); }
    }

    private static (double Cpu, long Working, long Heap, long Allocated) ClientSample()
    {
        using var self = Process.GetCurrentProcess();
        return (self.TotalProcessorTime.TotalMilliseconds, self.WorkingSet64, GC.GetTotalMemory(false), GC.GetTotalAllocatedBytes(true));
    }

    private static async Task<Wire> Connect(Uri url, Seat seat, HttpTransportType transport, Stats stats)
    {
        var hub = new HubConnectionBuilder().WithUrl(new Uri(url, "/gamehub"), options =>
        {
            options.Transports = transport;
            options.SkipNegotiation = transport == HttpTransportType.WebSockets;
            options.AccessTokenProvider = () => Task.FromResult<string?>(seat.Token);
            if (transport == HttpTransportType.LongPolling)
                options.HttpMessageHandlerFactory = inner => new PollCount(inner, stats);
        }).Build();
        var wire = new Wire(hub);
        hub.On<JsonElement>("UpdateMatch", packet =>
        {
            Interlocked.Add(ref stats.PushBytes, Encoding.UTF8.GetByteCount(packet.GetRawText()));
            Interlocked.Increment(ref stats.PushCount);
            var update = packet.Deserialize<DuelView>(Json)!;
            if (update.Revision < Interlocked.Exchange(ref wire.Revision, update.Revision)) Interlocked.Increment(ref wire.Regressions);
            wire.Feed.Writer.TryWrite(update);
        });
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await hub.StartAsync(timeout.Token);
            return wire;
        }
        catch { await wire.DisposeAsync(); throw; }
    }

    private sealed class PollCount(HttpMessageHandler inner, Stats stats) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            Interlocked.Add(ref stats.PollBytes, (await response.Content.ReadAsByteArrayAsync(cancellationToken)).LongLength);
            return response;
        }
    }

    private static async Task<Room> Open(Uri url, Pair fixture, HttpTransportType transport, Stats stats, Uri? slow)
    {
        var a = await Connect(url, fixture.A, transport, stats);
        try
        {
            var b = await Connect(slow ?? url, fixture.B, transport, stats);
            try
            {
                var joined = await Task.WhenAll(Prepare(a, fixture.A), Prepare(b, fixture.B));
                if (!(await Sync(a, fixture.Code, null)).Started) throw new InvalidOperationException("Room did not start.");
                return new(fixture, a, b, joined[1].Generation);
            }
            catch { await b.DisposeAsync(); throw; }
        }
        catch { await a.DisposeAsync(); throw; }

        async Task<DuelView> Prepare(Wire wire, Seat seat)
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var view = await wire.Hub.InvokeAsync<DuelView>("JoinBattle", fixture.Code, stop.Token);
            wire.Next = view.NextSequence;
            await Act(wire, new(DuelAction.SelectDeck, Reference: seat.Deck), null);
            await Act(wire, new(DuelAction.Ready), null);
            return view;
        }
    }

    private static async Task<DuelResult> Act(Wire wire, DuelCommand action, Stats? stats)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var command = action with { Sequence = wire.Next };
        if (stats is not null) Interlocked.Add(ref stats.SentJsonBytes, JsonSerializer.SerializeToUtf8Bytes(command, Json).Length);
        var watch = Stopwatch.GetTimestamp();
        DuelResult result;
        try { result = await wire.Hub.InvokeAsync<DuelResult>("Execute", command, stop.Token); }
        catch (OperationCanceledException error) when (stop.IsCancellationRequested)
        { throw new TimeoutException($"Execute did not acknowledge {action.Action} in 20 s.", error); }
        if (result.Status is not (DuelStatus.Applied or DuelStatus.Pending)) throw new InvalidOperationException("Unexpected command rejection: " + action.Action);
        stats?.Invocations.Add(Stopwatch.GetElapsedTime(watch).TotalMilliseconds);
        wire.Next = result.NextSequence;
        return result;
    }

    private static async Task<DuelView> Sync(Wire wire, string code, Stats? stats)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var watch = Stopwatch.GetTimestamp();
        var view = await wire.Hub.InvokeAsync<DuelView>("RequestSync", code, stop.Token);
        stats?.Syncs.Add(Stopwatch.GetElapsedTime(watch).TotalMilliseconds);
        return view;
    }

    private static async Task Play(Room room, int pace, bool interrupt, int history, Uri url, HttpTransportType transport, Stats stats)
    {
        var code = room.Fixture.Code;
        await Task.WhenAll(Player(room.A), Player(room.B));
        for (var i = 0; i < history; i++) await Act(room.A, new(DuelAction.Coin), stats);
        var before = await Sync(room.A, code, stats);
        Validate(before);
        if ((await Act(room.A, new(DuelAction.View, Target: before.Opponent!.Seat, Zone: ZoneType.Deck), stats)).Status != DuelStatus.Pending)
            throw new InvalidOperationException("Permission was not requested.");
        var request = (await Sync(room.B, code, stats)).Requests.Single(item => item.Status == PermissionStatus.Pending);
        await Act(room.B, new(DuelAction.Approve, Reference: request.Id), stats);
        var granted = await Sync(room.A, code, stats);
        if (granted.Views.Single().Cards is null || (await Sync(room.B, code, stats)).Views.Single().Cards is not null)
            throw new InvalidOperationException("Temporary view privacy mismatch.");
        if (interrupt)
        {
            var watch = Stopwatch.GetTimestamp();
            await room.B.Hub.StopAsync();
            await using var replacement = await Connect(url, room.Fixture.B, transport, stats);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var resumed = await replacement.Hub.InvokeAsync<DuelView>("ResumeBattle", code, room.GenerationB, stop.Token);
            stats.Reconnects.Add(Stopwatch.GetElapsedTime(watch).TotalMilliseconds);
            Validate(resumed);
            if (resumed.LogThrough < granted.LogThrough || resumed.Views.Length != 0) throw new InvalidOperationException("Reconnect snapshot mismatch.");
            replacement.Next = resumed.NextSequence;
            await Act(replacement, new(DuelAction.Coin), stats);
        }
        else await Act(room.A, new(DuelAction.EndView, Reference: granted.Views.Single().Id), stats);
        await Act(room.A, new(DuelAction.EndDuel), stats);
        var final = await Sync(room.A, code, stats);
        Validate(final);
        stats.Histories.Add(final.LogThrough);
        if (!final.Finished || room.A.Regressions != 0 || room.B.Regressions != 0)
            throw new InvalidOperationException("Finalization or revision monotonicity failed.");

        async Task Player(Wire wire)
        {
            foreach (var action in new[] { DuelAction.Draw, DuelAction.Shuffle, DuelAction.Coin, DuelAction.Dice, DuelAction.Life,
                         DuelAction.Draw, DuelAction.Coin, DuelAction.Dice })
            {
                var sent = Stopwatch.GetTimestamp();
                await Act(wire, new(action, Delta: action == DuelAction.Life ? -1 : 0), stats);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                try { while ((await wire.Feed.Reader.ReadAsync(deadline.Token)).NextSequence < wire.Next) { } }
                catch (OperationCanceledException error) when (deadline.IsCancellationRequested)
                { throw new TimeoutException($"Snapshot did not acknowledge {action} in 20 s.", error); }
                stats.Deliveries.Add(Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                if (pace > 0) await Task.Delay(pace);
            }
            var view = await Sync(wire, code, stats);
            await Act(wire, new(DuelAction.Move, Reference: view.Self.Hand[0].Reference, Zone: ZoneType.FieldMonster, Enabled: true), stats);
            var placed = (await Sync(wire, code, stats)).Self.Monsters[0]!.Reference;
            await Act(wire, new(DuelAction.Flip, Reference: placed), stats);
            var shown = (await Sync(wire, code, stats)).Self.Monsters[0]!;
            await Act(wire, new(DuelAction.Position, Reference: shown.Reference, Enabled: !shown.Defense), stats);
        }
    }

    private static async Task SlowRoom(Room room, SlowLink proxy, Uri url, HttpTransportType transport, Stats stats)
    {
        var code = room.Fixture.Code;
        await Act(room.A, new(DuelAction.Draw), stats);
        for (var i = 0; i < 180; i++)
        {
            await Act(room.A, new(DuelAction.Coin), stats);
            if (i % 10 == 0) await Task.Delay(100);
        }
        var current = await Sync(room.A, code, stats);
        Validate(current);
        var watch = Stopwatch.GetTimestamp();
        await proxy.CutAsync();
        await using var replacement = await Connect(url, room.Fixture.B, transport, stats);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var resumed = await replacement.Hub.InvokeAsync<DuelView>("ResumeBattle", code, room.GenerationB, stop.Token);
        stats.Reconnects.Add(Stopwatch.GetElapsedTime(watch).TotalMilliseconds);
        Validate(resumed);
        if (resumed.Revision < current.Revision || resumed.LogThrough != current.LogThrough ||
            !resumed.Log.SequenceEqual(current.Log) || room.B.Regressions != 0)
            throw new InvalidOperationException("Throttled peer failed to recover the current history.");
        await Act(room.A, new(DuelAction.EndDuel), stats);
        var final = await Sync(room.A, code, stats);
        Validate(final);
        if (!final.Finished) throw new InvalidOperationException("Throttled room did not finalize.");
        stats.Histories.Add(final.LogThrough);
    }

    private static void Validate(DuelView view)
    {
        var peer = view.Opponent ?? throw new InvalidOperationException("Missing second seat.");
        static int Count(DuelPlayerView p) => p.Deck.Length + p.Hand.Length + p.Graveyard.Length +
            p.Monsters.Count(card => card is not null) + p.Spells.Count(card => card is not null) + (p.Field is null ? 0 : 1);
        if (Count(view.Self) != 12 || Count(peer) != 12 ||
            peer.Deck.Concat(peer.Hand).Any(card => card.Details is not null) || view.Log.Length != view.LogThrough ||
            !view.Log.Select(entry => entry.Number).SequenceEqual(Enumerable.Range(1, view.Log.Length).Select(n => (long)n)))
            throw new InvalidOperationException("Conservation, privacy or contiguous public log failed.");
    }
}
