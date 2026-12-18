using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Security;

public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        var account = app.MapGroup("/auth");
        account.MapPost("/register", RegisterAsync).RequireRateLimiting("account").AddEndpointFilter<FormProtection>();
        account.MapPost("/login", LoginAsync).RequireRateLimiting("account").AddEndpointFilter<FormProtection>();
        account.MapPost("/logout", LogoutAsync).RequireAuthorization().AddEndpointFilter<FormProtection>();
        account.MapGet("/me", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { userId = SessionIdentity.UserIdFrom(context.User), nickname = context.User.Identity?.Name });
        }).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(HttpContext context, AccountService accounts)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var nickname = form["nickname"].ToString();
        var password = form["password"].ToString();
        if (!AccountService.IsNicknameValid(nickname) || !AccountService.IsPasswordValid(password))
            return Results.Redirect("/login?error=input");

        // Duplicate names and successful registration receive the same status and message.
        await accounts.RegisterAsync(nickname, password, context.RequestAborted);
        return Results.Redirect("/login?registered=1");
    }

    private static async Task<IResult> LoginAsync(HttpContext context, AccountService accounts, SessionStore sessions, ILogger<AccountService> logger)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var session = await accounts.LoginAsync(form["nickname"].ToString(), form["password"].ToString(), context.RequestAborted);
        if (session is null)
        {
            logger.LogInformation("Account sign-in rejected");
            return Results.Redirect("/login?error=1");
        }

        await sessions.RevokeAsync(context.User, context.RequestAborted);
        DeleteLegacyCookies(context);
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        await context.SignInAsync(scheme, session.CreatePrincipal(scheme),
            new AuthenticationProperties { ExpiresUtc = new DateTimeOffset(session.ExpiresAtUtc), AllowRefresh = false });
        logger.LogInformation("Account session created");
        return Results.Redirect("/lobby");
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, SessionStore sessions, ILogger<AccountService> logger)
    {
        await sessions.RevokeAsync(context.User, context.RequestAborted);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        DeleteLegacyCookies(context);
        logger.LogInformation("Account session revoked by logout");
        return Results.Redirect("/login");
    }

    private static void DeleteLegacyCookies(HttpContext context)
    {
        context.Response.Cookies.Delete("uid");
        context.Response.Cookies.Delete("nick");
    }
}
