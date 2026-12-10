using System.Globalization;
using System.Security.Claims;
using backend.Contracts.Reservations;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
            .WithMetadata(new RequestSizeLimitAttribute(JustificatifService.MaxProofBytes + 512 * 1024))
            .WithName("CancelMyReservation")
            .WithTags("Reservations");

        endpoints.MapDelete("/api/reservations/me/{sessionId:int}/justificatif/proof", DeleteMyProof)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) })
            .WithName("DeleteMyJustificatifProof")
            .WithTags("Reservations");

        return endpoints;
    }

    private static async Task<IResult> DeleteMyProof(
        int sessionId,
        JustificatifService justificatifService,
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

        return await justificatifService.DeleteProofAsync(clientId, sessionId, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound(new { error = "Justificatif introuvable." });
    }

    // JSON (confirmAfterDeadline only) or multipart (confirmAfterDeadline, comment, proof).
    private static async Task<IResult> CancelMyReservation(
        int sessionId,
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

        bool confirmAfterDeadline;
        CancellationJustification? justification = null;
        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            confirmAfterDeadline = bool.TryParse(form["confirmAfterDeadline"], out var confirmed) && confirmed;
            var comment = form["comment"].ToString().Trim();
            var file = form.Files["proof"];
            if (comment.Length > JustificatifService.MaxCommentLength)
            {
                return Results.BadRequest(new { error = "Le commentaire est trop long (500 caractères maximum)." });
            }

            byte[]? proof = null;
            string? contentType = null;
            if (file is { Length: > 0 })
            {
                if (file.Length > JustificatifService.MaxProofBytes)
                {
                    return Results.BadRequest(new { error = "Le fichier dépasse 5 Mo." });
                }

                if (!JustificatifService.AllowedContentTypes.Contains(file.ContentType))
                {
                    return Results.BadRequest(new { error = "Le fichier doit être un PDF, un JPEG ou un PNG." });
                }

                await using var stream = file.OpenReadStream();
                using var buffer = new MemoryStream((int)file.Length);
                await stream.CopyToAsync(buffer, cancellationToken);
                proof = buffer.ToArray();
                contentType = file.ContentType;
            }

            if (comment.Length > 0 || proof is not null)
            {
                justification = new CancellationJustification(comment.Length > 0 ? comment : null, proof, contentType);
            }
        }
        else
        {
            var request = await context.Request.ReadFromJsonAsync<CancelReservationRequest>(cancellationToken);
            if (request is null)
            {
                return Results.BadRequest(new { error = "Requête invalide." });
            }

            confirmAfterDeadline = request.ConfirmAfterDeadline;
        }

        var result = await sessionService.CancelClientReservationAsync(
            clientId, sessionId, confirmAfterDeadline, cancellationToken, justification);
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
