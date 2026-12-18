using System.Threading.Channels;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs.Runtime;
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
        var credential = host.Services.GetRequiredService<GameCredential>();
        var principal = new SessionIdentity(session.Id, session.UserId, session.User.Nickname, session.ExpiresAtUtc)
            .CreatePrincipal("Cookies");
        var token = await credential.IssueAsync(principal, Stop);
        Assert.NotNull(token);
        await using var connection = new HubConnectionBuilder().WithUrl("https://localhost/gamehub", options =>
        {
            options.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();

        var snapshots = Channel.CreateUnbounded<RuntimeMatch>();
        connection.On<RuntimeMatch>("UpdateMatch", match => snapshots.Writer.TryWrite(match));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await connection.StartAsync(Stop);
        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() =>
            connection.InvokeAsync("JoinBattle", "TEST", "Ignored client nickname", Guid.NewGuid(), Stop));
        await connection.InvokeAsync("JoinBattle", "TEST", Stop);
        var snapshot = await snapshots.Reader.ReadAsync(Stop).AsTask().WaitAsync(TimeSpan.FromSeconds(5), Stop);
        var player = Assert.Single(snapshot.Players);
        Assert.Equal(session.UserId, player.UserId);
        Assert.Equal("SignalRPlayer", player.Name);

        if (expire)
            await db.UserSessions.ExecuteUpdateAsync(set => set.SetProperty(item => item.ExpiresAtUtc, DateTime.UnixEpoch), Stop);
        else
        {
            using var logout = await AuthenticationTests.SubmitAsync(browser, "/auth/logout", "/login");
            Assert.Equal("/login", logout.Headers.Location?.OriginalString);
        }
        Assert.Null(await credential.IssueAsync(principal, Stop));
        var runtime = host.Services.GetRequiredService<IMatchRuntime>();
        await runtime.AdjustLifeAsync("TEST", session.UserId, -50);
        Assert.False(snapshots.Reader.TryRead(out _));
        using var transport = host.CreateHttpsClient();
        transport.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var reconnect = await transport.PostAsync("/gamehub/negotiate?negotiateVersion=1", null, Stop);
        Assert.Equal(HttpStatusCode.Forbidden, reconnect.StatusCode);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), Stop);
        await Assert.ThrowsAsync<InvalidOperationException>(() => connection.InvokeAsync("RequestSync", "TEST", Stop));
        Assert.False(snapshots.Reader.TryRead(out _));
    }
}
