using System.Globalization;
using System.Security.Claims;
using backend.Contracts.Reservations;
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

        endpoints.MapPost("/api/reservations/me/{sessionId:int}/cancel", CancelMyReservation)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) })
            .WithName("CancelMyReservation")
            .WithTags("Reservations");

        return endpoints;
    }

    private static async Task<IResult> CancelMyReservation(
        int sessionId,
        CancelReservationRequest request,
        SessionService sessionService,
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

        var result = await sessionService.CancelClientReservationAsync(
            clientId, sessionId, request.ConfirmAfterDeadline, cancellationToken);
        return result.Status switch
        {
            CancelClientReservationStatus.Cancelled =>
                Results.Ok(new { creditRestored = result.CreditRestored }),
            CancelClientReservationStatus.ConfirmationRequired =>
                Results.Conflict(new
                {
                    code = "confirmation_required",
                    message = "Le délai d’annulation est dépassé. La séance ne sera pas rendue à votre abonnement. Confirmer l’annulation ?"
                }),
            CancelClientReservationStatus.SessionNotFound => Results.NotFound(new { error = "Séance introuvable." }),
            CancelClientReservationStatus.ReservationNotFound => Results.NotFound(new { error = "Réservation introuvable." }),
            CancelClientReservationStatus.AlreadyCancelled =>
                Results.Conflict(new { error = "Cette réservation est déjà annulée." }),
            CancelClientReservationStatus.SessionUnavailable =>
                Results.Conflict(new { error = "Cette séance ne peut plus être annulée." }),
            _ => throw new InvalidOperationException("Unknown client reservation cancellation status.")
        };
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
