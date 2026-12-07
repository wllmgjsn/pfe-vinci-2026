using System.Globalization;
using System.Security.Claims;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class ReservationHistoryEndpoints
{
    public static IEndpointRouteBuilder MapReservationHistoryEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/reservations/me/upcoming", GetMyUpcoming)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) })
            .WithName("GetMyUpcomingReservations")
            .WithTags("Reservations");

        endpoints.MapGet("/api/reservations/me/history", GetMyHistory)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) })
            .WithName("GetMyReservationHistory")
            .WithTags("Reservations");

        return endpoints;
    }

    private static async Task<IResult> GetMyUpcoming(
        ReservationHistoryService historyService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var clientId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await historyService.GetUpcomingForClientAsync(clientId, cancellationToken));
    }

    private static async Task<IResult> GetMyHistory(
        ReservationHistoryService historyService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var clientId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await historyService.GetForClientAsync(clientId, cancellationToken));
    }
}
