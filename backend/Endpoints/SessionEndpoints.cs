using System.Security.Claims;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/sessions", GetSchedule);
        endpoints.MapPost("/api/sessions/{sessionId:int}/reservations", BookSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) });

        return endpoints;
    }

    private static async Task<IResult> GetSchedule(
        SessionService sessionService, HttpContext context, CancellationToken cancellationToken)
    {
        int? clientId = context.User.IsInRole(nameof(Role.Client))
            && int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : null;

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await sessionService.GetSchedule(clientId, cancellationToken));
    }

    private static async Task<IResult> BookSession(
        int sessionId, HttpContext context, BookingService bookingService,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
        {
            return Results.Unauthorized();
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var result = await bookingService.BookAsync(clientId, sessionId, cancellationToken);
        return result.Failure switch
        {
            null => Results.Ok(result.Booking),
            BookingFailure.SessionNotFound => Results.NotFound(new { error = "Séance introuvable." }),
            BookingFailure.SessionCancelled => Refuse("Cette séance est annulée."),
            BookingFailure.DeadlinePassed => Refuse("Le délai de réservation est dépassé."),
            BookingFailure.AlreadyBooked => Refuse("Tu es déjà inscrit à cette séance."),
            BookingFailure.SessionFull => Refuse("Cette séance est complète."),
            BookingFailure.NoActiveSubscription => Refuse("Tu n’as pas d’abonnement actif pour cette activité."),
            BookingFailure.OutsideValidity => Refuse("La séance est hors de la période de validité de ton abonnement."),
            BookingFailure.NoCredits => Refuse("Il ne reste plus de séance sur ton abonnement."),
            BookingFailure.ConcurrentChange => Refuse("Les places ou les crédits ont changé. Réessaie."),
            _ => throw new InvalidOperationException("Unknown booking failure.")
        };
    }

    private static IResult Refuse(string error) => Results.Conflict(new { error });
}
