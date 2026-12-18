using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

internal sealed class DuelTestClient(HubConnection connection, Guid userId, Guid deckId) : IAsyncDisposable
{
    public HubConnection Connection { get; } = connection;
    public Guid UserId { get; } = userId;
    public Guid DeckId { get; } = deckId;
    public Channel<JsonElement> Updates { get; } = Channel.CreateUnbounded<JsonElement>();
    public string Code { get; private set; } = "";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    public static async Task<DuelTestClient> ConnectAsync(ApplicationTests.TestHost host, Guid id, Guid deckId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var session = await db.UserSessions.Include(s => s.User).SingleAsync(s => s.UserId == id, Stop);
        var credential = host.Services.GetRequiredService<GameCredential>();
        var principal = new SessionIdentity(session.Id, session.UserId, session.User.Nickname, session.ExpiresAtUtc).CreatePrincipal("Cookies");
        var token = await credential.IssueAsync(principal, Stop);
        Assert.NotNull(token);
        var connection = new HubConnectionBuilder().WithUrl("https://localhost/gamehub", options =>
        {
            options.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();
        var client = new DuelTestClient(connection, id, deckId);
        connection.On<JsonElement>("UpdateMatch", payload => client.Updates.Writer.TryWrite(payload.Clone()));
        await connection.StartAsync(Stop);
        return client;
    }

    public async Task Join(string code)
    {
        await Connection.InvokeAsync("JoinBattle", code, Stop);
        Code = code;
    }

    public async Task<DuelView> Resume(string code, long generation)
    {
        var view = await Connection.InvokeAsync<DuelView>("ResumeBattle", code, generation, Stop);
        Code = code;
        return view;
    }

    public Task<DuelView> Sync() => Connection.InvokeAsync<DuelView>("RequestSync", Code, Stop);
    public Task<DuelResult> Send(DuelCommand command) => Connection.InvokeAsync<DuelResult>("Execute", command, Stop);
    public async Task<DuelResult> Act(DuelCommand command) => await Send(command with { Sequence = (await Sync()).NextSequence });

    public async Task<string> PayloadAt(long revision)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            var json = await Updates.Reader.ReadAsync(timeout.Token);
            if (json.GetProperty("revision").GetInt64() >= revision) return json.GetRawText();
        }
    }

    public async Task<DuelView> WaitForView(Func<DuelView, bool> predicate)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        while (true)
        {
            var update = (await Updates.Reader.ReadAsync(timeout.Token)).Deserialize<DuelView>(options)!;
            if (predicate(update)) return update;
        }
    }

    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}

internal sealed class DuelFixture(ApplicationTests.TestHost? host = null) : IAsyncDisposable
{
    public ApplicationTests.TestHost Host { get; } = host ?? new();
    private readonly List<DuelTestClient> _clients = [];
    public DuelTestClient A { get; private set; } = default!;
    public DuelTestClient B { get; private set; } = default!;
    public DuelTestClient Outsider { get; private set; } = default!;
    public string Code => A.Code;
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    public async Task Initialize(bool start = true, bool outsider = false)
    {
        await Host.MigrateAsync(Stop);
        await using var scope = Host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var first = Seed(db, "Alpha");
        var second = Seed(db, "Beta");
        var third = outsider ? Seed(db, "Unseated") : null;
        await db.SaveChangesAsync(Stop);
        var seats = Host.Services.GetRequiredService<MatchSeats>();
        var code = await seats.CreateAsync(Identity(first.User), Stop);
        Assert.True(await seats.JoinAsync(code, Identity(second.User), Stop));
        A = await Open(first.UserId, first.Id);
        await A.Join(code);
        B = await Open(second.UserId, second.Id);
        await B.Join(code);
        if (third is not null) Outsider = await Open(third.UserId, third.Id);
        if (!start) return;
        Assert.Equal(DuelStatus.Applied, (await A.Act(new(DuelAction.SelectDeck, Reference: A.DeckId))).Status);
        Assert.Equal(DuelStatus.Applied, (await B.Act(new(DuelAction.SelectDeck, Reference: B.DeckId))).Status);
        Assert.Equal(DuelStatus.Applied, (await A.Act(new(DuelAction.Ready))).Status);
        Assert.Equal(DuelStatus.Applied, (await B.Act(new(DuelAction.Ready))).Status);
        Assert.True((await B.Sync()).Started);
    }

    public async Task<DuelTestClient> Open(Guid userId, Guid deckId)
    {
        var connection = await DuelTestClient.ConnectAsync(Host, userId, deckId);
        _clients.Add(connection);
        return connection;
    }

    public async Task<DuelTestClient> Reconnect(DuelTestClient prior)
    {
        _clients.Remove(prior);
        await prior.DisposeAsync();
        var connection = await Open(prior.UserId, prior.DeckId);
        await connection.Join(prior.Code);
        return connection;
    }

    private static Deck Seed(GameDbContext db, string name)
    {
        var user = new User { Nickname = name };
        db.UserSessions.Add(new UserSession { User = user, CredentialVersion = user.CredentialVersion,
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1) });
        var deck = new Deck { User = user, Name = $"Deck-{name}" };
        for (var i = 0; i < 6; i++)
            deck.Cards.Add(new DeckCard { Card = new Card { Name = $"{name}-hidden-{i}",
                Description = $"{name}-private-description-{i}", ImageUrl = $"https://example.invalid/{name}-image-{i}", Attack = 10100 + i } });
        db.Decks.Add(deck);
        return deck;
    }

    private static SessionIdentity Identity(User user) => new(Guid.Empty, user.Id, user.Nickname, DateTime.UtcNow.AddHours(1));

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        await Host.DisposeAsync();
    }
}
