using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh.Benchmarks;

internal sealed class DuelBenchmarks(BenchHost host)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentBag<TransportCount> _transports = [];
    private readonly ConcurrentBag<double> _commands = [], _delivery = [], _sync = [], _reconnect = [];
    private long _payloadBytes, _updates, _failures, _actions;
    private static int _number;

    internal sealed record Seat(SessionIdentity Identity, Guid Deck);
    private sealed record Room(string Code, Seat First, Seat Second, Wire A, Wire B) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await A.DisposeAsync(); await B.DisposeAsync(); }
    }

    private sealed class Wire(HubConnection hub) : IAsyncDisposable
    {
        public HubConnection Hub { get; } = hub;
        public long Sequence { get; set; } = 1;
        public Channel<DuelView> Updates { get; } = Channel.CreateBounded<DuelView>(new BoundedChannelOptions(1)
            { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
        public ValueTask DisposeAsync() => Hub.DisposeAsync();
    }

    private async Task<Wire> Connect(Seat seat)
    {
        var credential = host.Services.GetRequiredService<GameCredential>();
        var token = await credential.IssueAsync(seat.Identity.CreatePrincipal("Cookies")) ?? throw new InvalidOperationException("Fixture session unavailable.");
        var hub = new HubConnectionBuilder().WithUrl("https://localhost/gamehub", options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            options.HttpMessageHandlerFactory = _ =>
            {
                var transport = new TransportCount(host.Server.CreateHandler());
                _transports.Add(transport);
                return transport;
            };
        }).Build();
        var wire = new Wire(hub);
        hub.On<JsonElement>("UpdateMatch", packet =>
        {
            Interlocked.Add(ref _payloadBytes, Encoding.UTF8.GetByteCount(packet.GetRawText()));
            Interlocked.Increment(ref _updates);
            wire.Updates.Writer.TryWrite(packet.Deserialize<DuelView>(Json)!);
        });
        try { await hub.StartAsync(); return wire; }
        catch { await hub.DisposeAsync(); throw; }
    }

    private async Task<Room> CreateRoom(bool start = true)
    {
        var serial = Interlocked.Increment(ref _number);
        await using var db = host.Context();
        Seat Make(int index)
        {
            var user = new User { Nickname = $"Bench {serial} P{index}" };
            var session = new UserSession { User = user, CredentialVersion = user.CredentialVersion, ExpiresAtUtc = DateTime.UtcNow.AddHours(1) };
            var deck = new Deck { User = user, Name = "Synthetic deck" };
            for (var i = 1; i <= 4; i++) deck.Cards.Add(new DeckCard { CardId = BenchHost.CatalogId(i + index * 4), Count = 3 });
            db.AddRange(deck, session);
            return new(new SessionIdentity(session.Id, user.Id, user.Nickname, session.ExpiresAtUtc), deck.Id);
        }
        var a = Make(1);
        var b = Make(2);
        await db.SaveChangesAsync();
        var seats = host.Services.GetRequiredService<MatchSeats>();
        var code = await seats.CreateAsync(a.Identity, CancellationToken.None);
        if (!await seats.JoinAsync(code, b.Identity, CancellationToken.None)) throw new InvalidOperationException("Fixture room full.");
        var first = await Connect(a);
        try
        {
            var second = await Connect(b);
            var room = new Room(code, a, b, first, second);
            try
            {
                await Task.WhenAll(Prepare(first, a), Prepare(second, b));
                if (start && !(await Sync(first, code)).Started) throw new InvalidOperationException("Fixture did not start.");
                return room;
            }
            catch { await second.DisposeAsync(); throw; }
        }
        catch { await first.DisposeAsync(); throw; }

        async Task Prepare(Wire wire, Seat seat)
        {
            await wire.Hub.InvokeAsync<DuelView>("JoinBattle", code);
            await Act(wire, new(DuelAction.SelectDeck, Reference: seat.Deck), measured: false);
            if (start) await Act(wire, new(DuelAction.Ready), measured: false);
        }
    }

    private async Task<DuelResult> Act(Wire wire, DuelCommand command, bool measured = true)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var start = Stopwatch.GetTimestamp();
        var result = await wire.Hub.InvokeAsync<DuelResult>("Execute", command with { Sequence = wire.Sequence }, deadline.Token);
        if (result.Status is DuelStatus.OutOfSequence or DuelStatus.Rejected) throw new InvalidOperationException("Synthetic action rejected.");
        wire.Sequence = result.NextSequence;
        if (measured)
        {
            _commands.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Interlocked.Increment(ref _actions);
        }
        return result;
    }

    private async Task<DuelView> Sync(Wire wire, string code)
    {
        var start = Stopwatch.GetTimestamp();
        var view = await wire.Hub.InvokeAsync<DuelView>("RequestSync", code);
        _sync.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return view;
    }

    private async Task Exercise(Room room, int pace, bool interrupt)
    {
        await Task.WhenAll(Player(room.A), Player(room.B));
        var before = await Sync(room.A, room.Code);
        var targeted = await Act(room.A, new(DuelAction.View, Target: before.Opponent!.Seat, Zone: ZoneType.Deck));
        if (targeted.Status != DuelStatus.Pending) throw new InvalidOperationException("Fixture privacy contract failed.");
        var request = (await Sync(room.B, room.Code)).Requests.Single(item => item.Status == PermissionStatus.Pending);
        await Act(room.B, new(DuelAction.Approve, Reference: request.Id));
        var granted = await Sync(room.A, room.Code);
        if (granted.Views.Single().Cards is null) throw new InvalidOperationException("Fixture did not receive the approved view.");
        if (interrupt)
        {
            var start = Stopwatch.GetTimestamp();
            await room.A.Hub.StopAsync();
            await using var newWire = await Connect(room.First);
            var resumed = await newWire.Hub.InvokeAsync<DuelView>("ResumeBattle", room.Code, granted.Generation);
            _reconnect.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (resumed.Views.Length != 0 || resumed.NextSequence != granted.NextSequence || resumed.Self.Life != granted.Self.Life)
                throw new InvalidOperationException("Fixture recovery violated duel invariants.");
        }
        else await Act(room.A, new(DuelAction.EndView, Reference: granted.Views.Single().Id));
        await Act(room.B, new(DuelAction.EndDuel));
        var finished = await Sync(room.B, room.Code);
        if (Total(finished.Self) + Total(finished.Opponent!) != 24 || !finished.Finished || finished.Views.Length != 0)
            throw new InvalidOperationException("Fixture violated conservation or finalization.");

        async Task Player(Wire wire)
        {
            foreach (var action in new[] { DuelAction.Draw, DuelAction.Shuffle, DuelAction.Coin, DuelAction.Dice, DuelAction.Life,
                         DuelAction.Draw, DuelAction.Coin, DuelAction.Dice })
            {
                var start = Stopwatch.GetTimestamp();
                await Act(wire, new(action, Delta: action == DuelAction.Life ? -1 : 0));
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while ((await wire.Updates.Reader.ReadAsync(deadline.Token)).NextSequence < wire.Sequence) { }
                _delivery.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (pace > 0) await Task.Delay(pace);
            }
            var projected = await Sync(wire, room.Code);
            await Act(wire, new(DuelAction.Move, Reference: projected.Self.Hand[0].Reference, Zone: ZoneType.FieldMonster, Enabled: true));
            var after = await Sync(wire, room.Code);
            await Act(wire, new(DuelAction.Flip, Reference: after.Self.Monsters[0]!.Reference));
        }
    }

    private static int Total(DuelPlayerView player) => player.Deck.Length + player.Hand.Length + player.Graveyard.Length +
        player.Monsters.Count(card => card is not null) + player.Spells.Count(card => card is not null) + (player.Field is null ? 0 : 1);

    public async Task<object> Run(int rooms, int pace, bool interrupt)
    {
        var setup = Stopwatch.GetTimestamp();
        var active = new List<Room>(rooms);
        try
        {
            // Stagger setup by groups to avoid benchmarking a stampede of EF migrations or password hashing.
            for (var i = 0; i < rooms; i += 4)
            {
                var pending = Enumerable.Range(i, Math.Min(4, rooms - i)).Select(_ => CreateRoom()).ToArray();
                try { await Task.WhenAll(pending); }
                finally { active.AddRange(pending.Where(task => task.IsCompletedSuccessfully).Select(task => task.Result)); }
            }
            var setupMs = Stopwatch.GetElapsedTime(setup).TotalMilliseconds;
            _commands.Clear(); _delivery.Clear(); _sync.Clear(); _reconnect.Clear();
            var startTransport = Transport();
            var updates = Interlocked.Read(ref _updates);
            var payload = Interlocked.Read(ref _payloadBytes);
            Interlocked.Exchange(ref _actions, 0);
            Interlocked.Exchange(ref _failures, 0);
            var start = Stopwatch.GetTimestamp();
            await Task.WhenAll(active.Select(async (room, index) =>
            {
                try { await Exercise(room, pace, interrupt && index % 5 == 0); }
                catch (Exception error)
                {
                    Interlocked.Increment(ref _failures);
                    Console.Error.WriteLine($"synthetic room exercise: {error.GetType().Name}: {error.Message}");
                }
            }));
            var activeMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var finalTransport = Transport();
            return new { rooms, connections = rooms * 2, paceMs = pace, interrupt, setupMs, activeMs, commands = _actions,
                failures = _failures, commandsPerSecond = _actions * 1000 / activeMs, invocationMs = Measurements.Summarize(_commands),
                actionToUpdateMs = Measurements.Summarize(_delivery), syncMs = Measurements.Summarize(_sync), reconnectMs = Measurements.Summarize(_reconnect),
                pushMessages = _updates - updates, pushJsonBytes = _payloadBytes - payload,
                transportResponseBytes = finalTransport.Rx - startTransport.Rx, transportRequestBytes = finalTransport.Tx - startTransport.Tx,
                transportResponses = finalTransport.Responses - startTransport.Responses };
        }
        finally { await Task.WhenAll(active.Select(room => room.DisposeAsync().AsTask())); }
    }

    public (int Rooms, int Workers) RuntimeCounts()
    {
        var runtime = host.Services.GetRequiredService<MatchRuntime>();
        return ((int)typeof(MatchRuntime).GetProperty("RoomCount", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(runtime)!,
            (int)typeof(MatchRuntime).GetProperty("DeliveryCount", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(runtime)!);
    }

    public async Task<Dictionary<string, object>> ObservePhases(Measurements measurements)
    {
        var rooms = new List<Room>();
        var samples = new Dictionary<string, object>();
        object State()
        {
            var counts = RuntimeCounts();
            return new { rooms = counts.Rooms, deliveryWorkers = counts.Workers };
        }
        async Task Phase(string label, Func<Task> operation) => samples[label] = new[] { await measurements.Measure(async () =>
        {
            await operation();
            return State();
        }) };
        await Phase("phases/empty", () => Task.CompletedTask);
        try
        {
            await Phase("phases/preparing", async () => { for (var i = 0; i < 5; i++) rooms.Add(await CreateRoom(start: false)); });
            await Phase("phases/active", async () =>
            {
                foreach (var room in rooms)
                {
                    await Act(room.A, new(DuelAction.Ready));
                    await Act(room.B, new(DuelAction.Ready));
                }
            });
            await Phase("phases/idleSweep", () => Task.Delay(3050));
            await Phase("phases/history500", async () =>
            {
                for (var i = 0; i < 500; i++) await Act(rooms[0].A, new(DuelAction.Dice));
                if ((await Sync(rooms[0].A, rooms[0].Code)).Log.Length != 501) throw new InvalidOperationException("Long history incomplete.");
            });
            await Phase("phases/finishedConnected", async () =>
            {
                foreach (var room in rooms) await Act(room.A, new(DuelAction.EndDuel));
            });
            await Phase("phases/disconnectedRetention", async () =>
            {
                await Task.WhenAll(rooms.Select(room => room.DisposeAsync().AsTask()));
                rooms.Clear();
            });
            await Phase("phases/expired", async () =>
            {
                for (var i = 0; i < 60 && RuntimeCounts().Rooms != 0; i++) await Task.Delay(100);
                if (RuntimeCounts() != (0, 0)) throw new InvalidOperationException("Lifecycle resources retained after expiry.");
            });
        }
        finally { await Task.WhenAll(rooms.Select(room => room.DisposeAsync().AsTask())); }
        return samples;
    }

    private (long Rx, long Tx, long Responses) Transport()
    {
        var current = _transports.Select(transport => transport.Read()).ToArray();
        return (current.Sum(item => item.Received), current.Sum(item => item.Sent), current.Sum(item => item.Responses));
    }

    public static (Func<DuelView> Project, long LogEntries) Projection(int events)
    {
        var assembly = typeof(MatchRuntime).Assembly;
        var type = assembly.GetType("YuGiOh_Unrestricted.Hubs.Runtime.DuelState", true)!;
        var seatType = assembly.GetType("YuGiOh_Unrestricted.Hubs.Runtime.DuelSeat", true)!;
        var state = Activator.CreateInstance(type, "BE0700", TimeProvider.System, new Random(7))!;
        var seat = Activator.CreateInstance(seatType, 1, Guid.NewGuid(), "Bench first")!;
        var second = Activator.CreateInstance(seatType, 2, Guid.NewGuid(), "Bench second")!;
        var seats = (IList)type.GetProperty("Seats")!.GetValue(state)!;
        seats.Add(seat); seats.Add(second);
        var log = type.GetMethod("Log", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object[] row = [seat, "Changed own life points from 8000 to 7999."];
        for (var i = 0; i < events; i++) log.Invoke(state, row);
        var method = type.GetMethod("ProjectUpdate") ?? type.GetMethod("Project")!;
        // A static page of board cards is intentionally omitted to isolate the history-dependent cost.
        object[] args = [seat];
        return (() => (DuelView)method.Invoke(state, args)!, events);
    }
}
