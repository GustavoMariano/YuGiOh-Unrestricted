using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Security;

namespace YuGiOh_Unrestricted;

internal static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this WebApplication app) =>
        app.MapPost("/import-cards", ImportAsync).RequireAuthorization(CatalogAdminRequirement.Policy);

    private static async Task<IResult> ImportAsync(HttpContext context, IAntiforgery antiforgery, SessionStore sessions,
        ICardService cards, ILoggerFactory loggerFactory)
    {
        var request = context.Request;
        var stop = context.RequestAborted;
        if (request.ContentLength > CardService.CatalogLimitBytes) return Error("size", StatusCodes.Status413PayloadTooLarge);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = CardService.CatalogLimitBytes;
        if (!request.HasJsonContentType()) return Error("format", StatusCodes.Status415UnsupportedMediaType);
        if (request.Headers.TryGetValue("X-Catalog-Filename", out var fileName) &&
            (fileName.Count != 1 || !Uri.UnescapeDataString(fileName.ToString()).EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            return Error("file", StatusCodes.Status400BadRequest);

        try
        {
            await antiforgery.ValidateRequestAsync(context);
            var actor = await sessions.ValidateAdminAsync(context.User, stop);
            if (actor is null) return Results.Forbid();
            return Results.Json(await cards.ImportCatalogAsync(request.Body, actor, stop));
        }
        catch (AntiforgeryValidationException) { return Error("token", StatusCodes.Status400BadRequest); }
        catch (UnauthorizedAccessException) { return Results.Forbid(); }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Error("size", StatusCodes.Status413PayloadTooLarge);
        }
        catch (CatalogInputException failure)
        {
            return failure.Error switch
            {
                CatalogInputError.TooLarge => Error("size", StatusCodes.Status413PayloadTooLarge),
                CatalogInputError.MissingData => Error("data", StatusCodes.Status400BadRequest),
                CatalogInputError.EmptyData => Error("empty", StatusCodes.Status400BadRequest),
                _ => Error("format", StatusCodes.Status400BadRequest)
            };
        }
        catch (Exception failure) when (failure is SqliteException or DbUpdateException)
        {
            loggerFactory.CreateLogger("CatalogImport").LogError("Catalog persistence failed ({FailureType}).",
                failure.GetType().Name);
            return Error("persist", StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult Error(string code, int status) => Results.Json(new { error = code }, statusCode: status);
}
