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
        try { return LocalRedirect($"/battle/{await seats.CreateAsync(actor, cancellationToken)}"); }
        catch (MatchUnavailableException)
        {
            var form = await Request.ReadFormAsync(cancellationToken);
            return form["lobbyFeedback"] == "1"
                ? LocalRedirect("/lobby?error=create")
                : Conflict("Battle could not be created.");
        }
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join(CancellationToken cancellationToken)
    {
        var actor = await sessions.ValidateAsync(User, cancellationToken);
        if (actor is null || string.IsNullOrWhiteSpace(actor.Nickname)) return Unauthorized();
        var form = await Request.ReadFormAsync(cancellationToken);
        var code = MatchSeats.Normalize(form["code"]);
        if (await seats.JoinAsync(code, actor, cancellationToken))
            return LocalRedirect($"/battle/{code}");

        return form["lobbyFeedback"] == "1"
            ? LocalRedirect("/lobby?error=join")
            : Conflict("Battle is unavailable or full.");
    }
}
