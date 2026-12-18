using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Controllers;

[Route("lobby")]
[Authorize]
[ValidateAntiForgeryToken]
public sealed class LobbyController(MatchSeats seats, SessionStore sessions) : Controller
{
    [HttpPost("create")]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var actor = await sessions.ValidateAsync(User, cancellationToken);
        if (actor is null || string.IsNullOrWhiteSpace(actor.Nickname)) return Unauthorized();
        return LocalRedirect($"/battle/{await seats.CreateAsync(actor, cancellationToken)}");
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join(CancellationToken cancellationToken)
    {
        var actor = await sessions.ValidateAsync(User, cancellationToken);
        if (actor is null || string.IsNullOrWhiteSpace(actor.Nickname)) return Unauthorized();
        var form = await Request.ReadFormAsync(cancellationToken);
        var code = MatchSeats.Normalize(form["code"]);
        return await seats.JoinAsync(code, actor, cancellationToken)
            ? LocalRedirect($"/battle/{code}")
            : Conflict("Battle is unavailable or full.");
    }
}
