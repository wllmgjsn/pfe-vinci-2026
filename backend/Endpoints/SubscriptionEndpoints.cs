using System.Globalization;
using System.Security.Claims;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SubscriptionEndpoints
{
    public static IEndpointRouteBuilder MapSubscriptionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/subscriptions/me", GetMySubscriptions)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Client}" })
            .WithName("GetMySubscriptions")
            .WithTags("Subscriptions");

        return endpoints;
    }

    private static async Task<IResult> GetMySubscriptions(
        SubscriptionService subscriptionService, HttpContext context, CancellationToken cancellationToken)
    {
        // The client id comes from the cookie only: a client can never read someone else's subscriptions.
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var clientId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await subscriptionService.GetOverviewAsync(clientId, cancellationToken));
    }
}
