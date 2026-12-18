using System.Security.Claims;

namespace YuGiOh_Unrestricted.Infrastructure.Security;

public sealed record SessionIdentity(Guid SessionId, Guid UserId, string Nickname, DateTime ExpiresAtUtc)
{
    public const string SessionClaim = "ygo:session";

    public static Guid UserIdFrom(ClaimsPrincipal? principal) =>
        principal?.Identity?.IsAuthenticated == true &&
        Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : Guid.Empty;

    public ClaimsPrincipal CreatePrincipal(string scheme) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, UserId.ToString()), new Claim(ClaimTypes.Name, Nickname),
            new Claim(SessionClaim, SessionId.ToString())], scheme));
}
