using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.Extensions.Options;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Security;

public sealed class GameCredential(
    SessionStore sessions, IOptionsMonitor<BearerTokenOptions> bearerOptions,
    IOptions<SessionOptions> settings, IWebHostEnvironment environment, TimeProvider clock)
{
    public const string Scheme = "GameConnection";

    public Uri? HubAddress()
    {
        var configured = settings.Value.GameHubOrigin ?? (environment.IsDevelopment() ? "http://localhost:5294" : null);
        if (Uri.TryCreate(configured, UriKind.Absolute, out var address) &&
            address.UserInfo.Length == 0 && (address.Scheme == Uri.UriSchemeHttps ||
                (environment.IsDevelopment() && address.Scheme == Uri.UriSchemeHttp && address.IsLoopback)))
            return new Uri(address, "/gamehub");

        return null;
    }

    public async Task<string?> IssueAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var session = await sessions.ValidateAsync(principal, cancellationToken);
        if (session is null)
            return null;

        var now = clock.GetUtcNow();
        var sessionEnd = new DateTimeOffset(session.ExpiresAtUtc, TimeSpan.Zero);
        var tokenEnd = now.AddMinutes(2);
        var properties = new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = tokenEnd < sessionEnd ? tokenEnd : sessionEnd };
        return bearerOptions.Get(Scheme).BearerTokenProtector.Protect(
            new AuthenticationTicket(session.CreatePrincipal(Scheme), properties, Scheme));
    }
}
