using System.Threading.Channels;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class GameAuthenticationTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GameConnectionUsesServerIdentityAndInvalidSessionReceivesNoMoreSnapshots(bool expire)
    {
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(Stop);
        using var browser = host.CreateHttpsClient();
        await AuthenticationTests.SignInAsync(browser, "SignalRPlayer");
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var session = await db.UserSessions.Include(s => s.User).SingleAsync(Stop);
        var other = new User { Nickname = "SignalROpponent" };
        db.UserSessions.Add(new UserSession { User = other, CredentialVersion = other.CredentialVersion, ExpiresAtUtc = DateTime.UtcNow.AddHours(1) });
        await db.SaveChangesAsync(Stop);
        var credential = host.Services.GetRequiredService<GameCredential>();
        var identity = new SessionIdentity(session.Id, session.UserId, session.User.Nickname, session.ExpiresAtUtc);
        var principal = identity.CreatePrincipal("Cookies");
        var roomSeats = host.Services.GetRequiredService<MatchSeats>();
        var code = await roomSeats.CreateAsync(identity, Stop);
        Assert.True(await roomSeats.JoinAsync(code, new SessionIdentity(Guid.Empty, other.Id, other.Nickname, DateTime.UtcNow.AddHours(1)), Stop));
        await using var counterpart = await DuelTestClient.ConnectAsync(host, other.Id, Guid.Empty);
        await counterpart.Join(code);
        var token = await credential.IssueAsync(principal, Stop);
        Assert.NotNull(token);
        await using var connection = new HubConnectionBuilder().WithUrl("https://localhost/gamehub", options =>
        {
            options.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();

        var snapshots = Channel.CreateUnbounded<DuelView>();
        connection.On<DuelView>("UpdateMatch", match => snapshots.Writer.TryWrite(match));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await connection.StartAsync(Stop);
        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() =>
            connection.InvokeAsync("JoinBattle", code, "Ignored client nickname", Guid.NewGuid(), Stop));
        await connection.InvokeAsync("JoinBattle", code, Stop);
        var snapshot = await snapshots.Reader.ReadAsync(Stop).AsTask().WaitAsync(TimeSpan.FromSeconds(5), Stop);
        Assert.Equal("SignalRPlayer", snapshot.Self.Name);
        Assert.Equal("SignalROpponent", snapshot.Opponent?.Name);

        if (expire)
            await db.UserSessions.Where(item => item.Id == session.Id).ExecuteUpdateAsync(
                set => set.SetProperty(item => item.ExpiresAtUtc, DateTime.UnixEpoch), Stop);
        else
        {
            using var logout = await AuthenticationTests.SubmitAsync(browser, "/auth/logout", "/login");
            Assert.Equal("/login", logout.Headers.Location?.OriginalString);
        }
        Assert.Null(await credential.IssueAsync(principal, Stop));
        await counterpart.Act(new(DuelAction.Ready));
        Assert.False(snapshots.Reader.TryRead(out _));
        using var transport = host.CreateHttpsClient();
        transport.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var reconnect = await transport.PostAsync("/gamehub/negotiate?negotiateVersion=1", null, Stop);
        Assert.Equal(HttpStatusCode.Forbidden, reconnect.StatusCode);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), Stop);
        await Assert.ThrowsAsync<InvalidOperationException>(() => connection.InvokeAsync("RequestSync", code, Stop));
        Assert.False(snapshots.Reader.TryRead(out _));
    }
}
