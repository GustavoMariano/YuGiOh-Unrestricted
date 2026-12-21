using Microsoft.AspNetCore.Authorization;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Security;

internal sealed class CatalogAdminRequirement : IAuthorizationRequirement
{
    public const string Policy = "CatalogAdmin";
}

internal sealed class CatalogAdminHandler(SessionStore sessions) : AuthorizationHandler<CatalogAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CatalogAdminRequirement requirement)
    {
        var stop = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await sessions.ValidateAdminAsync(context.User, stop) is not null)
            context.Succeed(requirement);
    }
}
