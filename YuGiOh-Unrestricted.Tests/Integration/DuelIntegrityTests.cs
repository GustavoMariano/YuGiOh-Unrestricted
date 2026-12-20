using System.Security.Claims;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs;
using YuGiOh_Unrestricted.Hubs.Runtime;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DuelIntegrityTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAcceptedDeckRemainsFrozenAfterStorageEditsAndDeletion()
    {
        await using var fixture = new DuelFixture();
        await fixture.Initialize(start: false);
        var first = fixture.A;
        var second = fixture.B;
        var select = new DuelCommand(DuelAction.SelectDeck, Reference: first.DeckId);
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.DeckCards.Where(entry => entry.DeckId == first.DeckId).ExecuteUpdateAsync(set => set.SetProperty(entry => entry.Count, 2), Stop);
        Assert.Equal(DuelStatus.Applied, (await first.Act(select)).Status);
        Assert.Equal(DuelStatus.Applied, (await first.Act(new(DuelAction.Ready))).Status);
        var prepared = (await first.Sync()).Self.Deck;
        Assert.Equal(12, prepared.Length);
        Assert.All(prepared.GroupBy(card => card.Details!.Name), copies => Assert.Equal(2, copies.Count()));

        await db.DeckCards.Where(entry => entry.DeckId == first.DeckId)
            .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.Count, int.MaxValue), Stop);
        Assert.Equal(DuelStatus.Rejected, (await first.Act(select)).Status);
        Assert.Equal(prepared, (await first.Sync()).Self.Deck);
        Assert.True((await first.Sync()).Self.Ready);

        await db.Decks.Where(deck => deck.Id == first.DeckId).ExecuteDeleteAsync(Stop);
        Assert.Equal(DuelStatus.Rejected, (await first.Act(select)).Status);
        Assert.Equal(DuelStatus.Applied, (await second.Act(new(DuelAction.SelectDeck, Reference: second.DeckId))).Status);
        Assert.Equal(DuelStatus.Applied, (await second.Act(new(DuelAction.Ready))).Status);
        var running = await first.Sync();
        Assert.True(running.Started);
        Assert.Equal(prepared.Select(card => card.Details!.Name).Order(), running.Self.Deck.Select(card => card.Details!.Name).Order());
        Assert.Empty(prepared.Select(card => card.Reference).Intersect(running.Self.Deck.Select(card => card.Reference)));
        Assert.Equal(DuelStatus.Rejected, (await first.Act(select)).Status);
        Assert.Equal(running.Self.Deck, (await first.Sync()).Self.Deck);
    }

    [Fact]
    public async Task ACorruptCatalogLinkDoesNotSilentlyDropAnEntryDuringSelection()
    {
        await using var fixture = new DuelFixture();
        await fixture.Initialize(start: false);
        var select = new DuelCommand(DuelAction.SelectDeck, Reference: fixture.A.DeckId);
        Assert.Equal(DuelStatus.Applied, (await fixture.A.Act(select)).Status);
        var prepared = (await fixture.A.Sync()).Self.Deck;

        // Create one legacy inconsistency in the fixture without changing the application's FK configuration.
        var temporarySetup = new SqliteConnectionStringBuilder(fixture.Host.ConnectionString) { ForeignKeys = false };
        await using var connection = new SqliteConnection(temporarySetup.ConnectionString);
        await connection.OpenAsync(Stop);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE DeckCards SET CardId = $missing WHERE Id = (SELECT Id FROM DeckCards WHERE DeckId = $deck LIMIT 1)";
        command.Parameters.AddWithValue("$deck", fixture.A.DeckId);
        command.Parameters.AddWithValue("$missing", Guid.NewGuid());
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Stop));

        Assert.Equal(DuelStatus.Rejected, (await fixture.A.Act(select)).Status);
        Assert.Equal(prepared, (await fixture.A.Sync()).Self.Deck);
        Assert.Empty((await fixture.A.Sync()).Log);
    }

    [Fact]
    public async Task DrawDefaultsToOneOverSignalRAndInternalIdentitiesNeverLeaveTheServer()
    {
        await using var fixture = new DuelFixture();
        await fixture.Initialize();
        var initial = await fixture.A.Sync();
        var malformed = new { action = DuelAction.Draw, sequence = initial.NextSequence, quantity = initial.Self.Deck.Length + 1 };
        var rejected = await fixture.A.Connection.InvokeAsync<DuelResult>("Execute", malformed, Stop);
        Assert.Equal(DuelStatus.Rejected, rejected.Status);
        Assert.Equal(initial.Log, (await fixture.A.Sync()).Log);
        var draw = new { action = DuelAction.Draw, sequence = rejected.NextSequence };
        Assert.Equal(DuelStatus.Applied, (await fixture.A.Connection.InvokeAsync<DuelResult>("Execute", draw, Stop)).Status);
        Assert.Equal(DuelStatus.OutOfSequence, (await fixture.A.Connection.InvokeAsync<DuelResult>("Execute", draw, Stop)).Status);
        var own = await fixture.A.Sync();
        var opponent = await fixture.B.Sync();
        Assert.Equal(own.Log, opponent.Log);
        Assert.Single(own.Self.Hand);
        Assert.Null(Assert.Single(opponent.Opponent!.Hand).Details);
        foreach (var client in new[] { fixture.A, fixture.B })
        {
            var payload = await client.PayloadAt(own.Revision);
            Assert.DoesNotContain("instanceId", payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("originSeat", payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("catalogId", payload, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task FailureDeliveringAProjectionDoesNotRollBackTheCommittedAction()
    {
        await using var fixture = new DuelFixture();
        await fixture.Initialize(start: false);
        var services = fixture.Host.Services;
        var transport = new DeliveryProbe();
        var sessions = services.GetRequiredService<SessionStore>();
        var delivery = new GameConnections(transport, sessions, NullLogger<GameConnections>.Instance);
        var seats = services.GetRequiredService<MatchSeats>();
        await using var runtime = new MatchRuntime(delivery, services.GetRequiredService<IServiceScopeFactory>(), seats, TimeProvider.System,
            Options.Create(new DuelRuntimeOptions()), NullLogger<MatchRuntime>.Instance);
        var roster = await seats.FindAsync(fixture.Code, fixture.A.UserId, Stop);
        Assert.NotNull(roster);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();

        async Task<TestCaller> Caller(DuelTestClient client, string id)
        {
            var stored = await db.UserSessions.Include(session => session.User).SingleAsync(session => session.UserId == client.UserId, Stop);
            return new(id, new SessionIdentity(stored.Id, stored.UserId, stored.User.Nickname, stored.ExpiresAtUtc).CreatePrincipal("Cookies"));
        }
        using var a = await Caller(fixture.A, "one");
        using var b = await Caller(fixture.B, "two");
        await runtime.AttachAsync(roster, fixture.A.UserId, a);
        await runtime.AttachAsync(roster, fixture.B.UserId, b);
        foreach (var (client, caller) in new[] { (fixture.A, a), (fixture.B, b) })
        {
            Assert.Equal(DuelStatus.Applied, (await runtime.ExecuteAsync(roster, client.UserId, caller,
                new(DuelAction.SelectDeck, 1, Reference: client.DeckId))).Status);
            Assert.Equal(DuelStatus.Applied, (await runtime.ExecuteAsync(roster, client.UserId, caller, new(DuelAction.Ready, 2))).Status);
        }

        transport.FailFor = b.ConnectionId;
        var draw = new DuelCommand(DuelAction.Draw, Sequence: 3);
        Assert.Equal(DuelStatus.Applied, (await runtime.ExecuteAsync(roster, fixture.A.UserId, a, draw)).Status);
        await b.Closed.WaitAsync(TimeSpan.FromSeconds(10), Stop);
        Assert.Equal(DuelStatus.OutOfSequence, (await runtime.ExecuteAsync(roster, fixture.A.UserId, a, draw)).Status);
        var committed = await runtime.SyncAsync(roster, fixture.A.UserId, a);
        Assert.Single(committed.Self.Hand);
        Assert.False(committed.Opponent!.Online);
        Assert.Single(committed.Log, entry => entry.Message.Contains("draw one card", StringComparison.Ordinal));
        Assert.Equal(committed.Revision, (await transport.WaitForAsync(a.ConnectionId, committed.Revision)).Revision);

        using var replacement = await Caller(fixture.B, "replacement");
        await runtime.AttachAsync(roster, fixture.B.UserId, replacement);
        var restored = await runtime.SyncAsync(roster, fixture.B.UserId, replacement);
        Assert.Equal(committed.Log, restored.Log);
        Assert.Null(Assert.Single(restored.Opponent!.Hand).Details);
    }

    [Fact]
    public async Task ASlowPrivateSnapshotIsCanceledAndNeverBlocksTheRoom()
    {
        var transport = new DeliveryProbe();
        await using var fixture = new DuelFixture(new ApplicationTests.TestHost
        {
            AdditionalServices = services => services.AddSingleton<IHubContext<GameHub>>(transport)
        });
        await fixture.Initialize();
        var target = (await fixture.B.Sync()).Self.Seat;
        Assert.Equal(DuelStatus.Applied, (await fixture.B.Act(new(DuelAction.SetPermission, Enabled: true))).Status);
        var recipient = fixture.A.Connection.ConnectionId!;
        var hold = transport.Hold(recipient, view => view.Views.Any(item => item.Cards is not null));
        Assert.Equal(DuelStatus.Applied, (await fixture.A.Act(new(DuelAction.View, Target: target, Zone: ZoneType.Deck)))
            .Status);
        await hold.Entered.WaitAsync(TimeSpan.FromSeconds(5), Stop);
        var visible = await fixture.B.Sync();
        var close = new DuelCommand(DuelAction.EndView, Reference: Assert.Single(visible.Views).Id);
        var closed = await fixture.B.Act(close).WaitAsync(TimeSpan.FromSeconds(3), Stop);
        Assert.Equal(DuelStatus.Applied, closed.Status);
        await hold.Canceled.WaitAsync(TimeSpan.FromSeconds(5), Stop);
        var confirmed = await fixture.A.Sync();
        var delivered = await transport.WaitForAsync(recipient, confirmed.Revision);
        Assert.Empty(delivered.Views);
        Assert.DoesNotContain(transport.Sent, item => item.Connection == recipient && item.View.Views.Any(shared => shared.Cards is not null));
        Assert.Equal(DuelStatus.Applied, (await fixture.B.Act(new(DuelAction.Draw))).Status);
        Assert.Equal(12, (await fixture.A.Sync()).Self.Deck.Length + (await fixture.B.Sync()).Self.Deck.Length + 1);
    }

    [Fact]
    public async Task SendingPastTheDeadlineDetachesOnlyTheSlowConnection()
    {
        var transport = new DeliveryProbe();
        await using var fixture = new DuelFixture(new ApplicationTests.TestHost
        {
            AdditionalServices = services =>
            {
                services.AddSingleton<IHubContext<GameHub>>(transport);
                services.PostConfigure<DuelRuntimeOptions>(options => options.SendTimeoutSeconds = 1);
            }
        });
        await fixture.Initialize();
        var initial = await fixture.B.Sync();
        var hold = transport.Hold(fixture.B.Connection.ConnectionId!, view => view.Opponent?.Hand.Length == 1);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.B.Connection.Closed += _ => { disconnected.TrySetResult(); return Task.CompletedTask; };
        Assert.Equal(DuelStatus.Applied, (await fixture.A.Act(new(DuelAction.Draw))).Status);
        await hold.Entered.WaitAsync(TimeSpan.FromSeconds(8), Stop);
        await hold.Canceled.WaitAsync(TimeSpan.FromSeconds(8), Stop);
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(8), Stop);
        var kept = await fixture.A.Sync();
        Assert.False(kept.Opponent!.Online);
        Assert.Single(kept.Self.Hand);
        var replacement = await fixture.Open(fixture.B.UserId, fixture.B.DeckId);
        var restored = await replacement.Resume(fixture.Code, initial.Generation);
        Assert.True(restored.Self.Online);
        Assert.Single(restored.Opponent!.Hand);
        Assert.Equal(kept.Log, restored.Log);
    }

    private sealed class TestCaller(string connectionId, ClaimsPrincipal principal) : HubCallerContext, IDisposable
    {
        private readonly CancellationTokenSource _closed = new();
        private readonly TaskCompletionSource _closedEvent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Closed => _closedEvent.Task;
        public override string ConnectionId => connectionId;
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal User => principal;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => _closed.Token;
        public override void Abort()
        {
            _closed.Cancel();
            _closedEvent.TrySetResult();
        }
        public void Dispose() => _closed.Dispose();
    }

    private sealed class DeliveryProbe : IHubContext<GameHub>, IHubClients
    {
        public sealed class HoldPoint(string id, Func<DuelView, bool> predicate)
        {
            private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource _canceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task Entered => _entered.Task;
            public Task Canceled => _canceled.Task;
            public async Task WaitAsync(string connection, DuelView view, CancellationToken cancellationToken)
            {
                if (id != connection || !predicate(view)) return;
                _entered.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                finally { if (cancellationToken.IsCancellationRequested) _canceled.TrySetResult(); }
            }
        }

        public string? FailFor { get; set; }
        private HoldPoint? _hold;
        private readonly Channel<(string Connection, DuelView View)> _received = Channel.CreateUnbounded<(string, DuelView)>();
        public System.Collections.Concurrent.ConcurrentQueue<(string Connection, DuelView View)> Sent { get; } = new();
        public HoldPoint Hold(string id, Func<DuelView, bool> predicate) => _hold = new HoldPoint(id, predicate);
        public async Task<DuelView> WaitForAsync(string id, long revision)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (true)
            {
                var (connection, view) = await _received.Reader.ReadAsync(timeout.Token);
                if (connection == id && view.Revision >= revision) return view;
            }
        }
        IHubClients IHubContext<GameHub>.Clients => this;
        IGroupManager IHubContext<GameHub>.Groups => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => new ClientProbe(this, connectionId);
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
        public IClientProxy Group(string groupName) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy User(string userId) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();

        private sealed class ClientProbe(DeliveryProbe probe, string connectionId) : IClientProxy
        {
            public async Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
            {
                if (connectionId == probe.FailFor) throw new IOException("Synthetic delivery failure.");
                Assert.Equal("UpdateMatch", method);
                var snapshot = Assert.IsType<DuelView>(Assert.Single(args));
                if (probe._hold is { } hold) await hold.WaitAsync(connectionId, snapshot, cancellationToken);
                probe.Sent.Enqueue((connectionId, snapshot));
                probe._received.Writer.TryWrite((connectionId, snapshot));
            }
        }
    }
}
