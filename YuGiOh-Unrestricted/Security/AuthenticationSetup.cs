using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using System.Threading.RateLimiting;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Hubs;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Security;

public static class AuthenticationSetup
{
    public static void AddGameAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var development = builder.Environment.IsDevelopment();
        var configuration = builder.Configuration.GetSection("Authentication");
        services.AddOptions<SessionOptions>().Bind(configuration).Validate(options =>
            options.LifetimeMinutes is >= 1 and <= 1440 && options.AttemptsPerOrigin is >= 1 and <= 60 &&
            options.RevalidationSeconds is >= 1 and <= 60).ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.Configure<PasswordHasherOptions>(o => o.IterationCount = 600_000);
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddSingleton<AccountService>();
        services.AddSingleton<SessionStore>();
        services.AddSingleton<GameConnections>();
        services.AddSingleton<GameCredential>();
        services.AddScoped<AuthenticationStateProvider, SessionAuthenticationStateProvider>();
        services.AddCascadingAuthenticationState();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "ygo.session";
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.SlidingExpiration = false;
                options.Events.OnValidatePrincipal = async context =>
                {
                    var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionStore>();
                    var identity = await sessions.ValidateAsync(context.Principal, context.HttpContext.RequestAborted);
                    if (identity is null)
                        context.RejectPrincipal();
                    else
                        context.ReplacePrincipal(identity.CreatePrincipal(CookieAuthenticationDefaults.AuthenticationScheme));
                };
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            })
            .AddBearerToken(GameCredential.Scheme);
        services.AddAuthorization(options => options.AddPolicy(GameCredential.Scheme, policy => policy
            .AddAuthenticationSchemes(GameCredential.Scheme).RequireAuthenticatedUser()
            .RequireAssertion(async context => context.Resource is HttpContext http &&
                await http.RequestServices.GetRequiredService<SessionStore>().ValidateAsync(context.User, http.RequestAborted) is not null)));
        services.AddAuthorization(options => options.AddPolicy("CatalogOperator", policy => policy
            .RequireAuthenticatedUser().RequireAssertion(context =>
            {
                var userId = SessionIdentity.UserIdFrom(context.User);
                return userId != Guid.Empty && builder.Configuration.GetSection("Catalog:OperatorIds").GetChildren()
                    .Any(entry => Guid.TryParse(entry.Value, out var id) && id == userId);
            })));
        services.AddAntiforgery(options => options.Cookie.SecurePolicy =
            development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
        services.Configure<FormOptions>(options =>
        {
            options.ValueLengthLimit = 4096;
            options.ValueCountLimit = 32;
        });
        services.AddHttpsRedirection(options => options.HttpsPort = configuration.GetValue("HttpsPort", 443));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                HttpMethods.IsPost(http.Request.Method) && IsAccountAttempt(http.Request.Path)
                    ? RateLimitPartition.GetConcurrencyLimiter("account", _ => new ConcurrencyLimiterOptions { PermitLimit = 4, QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter("other"));
            options.AddPolicy("account", http =>
            {
                // Bucket the origin into a bounded set; no permanent username-based lockout.
                var origin = http.Connection.RemoteIpAddress;
                var key = (uint)(origin?.GetHashCode() ?? 0) % 1024;
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuration.GetValue("AttemptsPerOrigin", 10),
                    Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                });
            });
        });
    }

    private static bool IsAccountAttempt(PathString path) =>
        path.StartsWithSegments("/auth/login") || path.StartsWithSegments("/auth/register");
}
