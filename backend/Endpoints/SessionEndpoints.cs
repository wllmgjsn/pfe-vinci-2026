using System.Security.Claims;
using System.Text.Json;
using backend.Contracts.Reservations;
using backend.Contracts.ScheduledSessions;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/sessions", GetSchedule).AllowAnonymous();
        endpoints.MapGet("/api/sessions/mine", GetCoachSchedule)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Coach.ToString() })
            .WithName("GetCoachSchedule")
            .WithTags("Sessions");
        endpoints.MapGet("/api/sessions/{sessionId:int}/participants", GetParticipants)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("GetSessionParticipants")
            .WithTags("Sessions");
        endpoints.MapPut(
                "/api/sessions/{sessionId:int}/participants/{clientId:int}/attendance",
                UpdateAttendance)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("UpdateSessionAttendance")
            .WithTags("Sessions");
        endpoints.MapPost("/api/sessions/{sessionId:int}/participants", AddClientToSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("AddClientToSession")
            .WithTags("Sessions");
        endpoints.MapDelete(
                "/api/sessions/{sessionId:int}/participants/{clientId:int}",
                RemoveClientFromSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("RemoveClientFromSession")
            .WithTags("Sessions");
        endpoints.MapPost("/api/sessions/{sessionId:int}/cancel", CancelSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("CancelSession")
            .WithTags("Sessions");

        endpoints.MapPost("/api/sessions/{sessionId:int}/reservations", BookSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) });

        endpoints.MapGet("/api/sessions/{sessionId:int}/reservations/options", GetBookingOptions)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) });

        endpoints.MapGet("/api/sessions/{sessionId:int}/reservations/single", PreviewSingleSession)
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Client) });
        endpoints.MapPost("/api/sessions/{sessionId:int}/reservations/single/simulate-payment", PayForSingleSession)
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

    private static async Task<IResult> GetCoachSchedule(
        SessionService sessionService, HttpContext context, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var coachId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await sessionService.GetCoachScheduleAsync(coachId, cancellationToken));
    }

    private static Task<IResult> BookSession(
        int sessionId, HttpContext context, BookingService bookingService, CancellationToken cancellationToken) =>
        CreateBooking(sessionId, context, bookingService, isSingleSession: false, cancellationToken);

    private static Task<IResult> PayForSingleSession(
        int sessionId, HttpContext context, BookingService bookingService, CancellationToken cancellationToken) =>
        CreateBooking(sessionId, context, bookingService, isSingleSession: true, cancellationToken);

    private static async Task<IResult> GetBookingOptions(
        int sessionId, HttpContext context, BookingService bookingService, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "private, no-store";
        var (options, failure) = await bookingService.GetOptionsAsync(clientId, sessionId, cancellationToken);
        return failure is { } reason ? BookingError(reason) : Results.Ok(options);
    }

    private static async Task<IResult> PreviewSingleSession(
        int sessionId, HttpContext context, BookingService bookingService, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "private, no-store";
        var (summary, failure) = await bookingService.PreviewSingleSessionAsync(clientId, sessionId, cancellationToken);
        return failure is { } reason ? BookingError(reason) : Results.Ok(summary);
    }

    private static async Task<IResult> CreateBooking(
        int sessionId, HttpContext context, BookingService bookingService, bool isSingleSession,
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

        BookingRequest? request;
        try
        {
            request = await context.Request.ReadFromJsonAsync<BookingRequest>(cancellationToken);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Demande de réservation invalide." });
        }

        var result = isSingleSession
            ? await bookingService.BookSingleSessionAsync(clientId, sessionId, cancellationToken)
            : await bookingService.BookAsync(clientId, sessionId, request?.SubscriptionId, cancellationToken);
        return result.Failure is { } reason ? BookingError(reason) : Results.Ok(result.Booking);
    }

    private static IResult BookingError(BookingFailure failure) =>
        failure switch
        {
            BookingFailure.SessionNotFound => Results.NotFound(new { error = "Séance introuvable." }),
            BookingFailure.SessionCancelled => Refuse("Cette séance est annulée."),
            BookingFailure.DeadlinePassed => Refuse("Le délai de réservation est dépassé."),
            BookingFailure.AlreadyBooked => Refuse("Vous êtes déjà inscrit à cette séance."),
            BookingFailure.SessionFull => Refuse("Cette séance est complète."),
            BookingFailure.NoActiveSubscription => Refuse("Vous n’avez pas d’abonnement pour cette activité."),
            BookingFailure.OutsideValidity => Refuse("Cette séance ne tient pas dans la période de validité de votre abonnement."),
            BookingFailure.NoCredits => Refuse("Il ne reste plus de séance sur votre abonnement."),
            BookingFailure.ConfirmationRequired => Refuse("Choisissez l’abonnement à utiliser pour cette séance."),
            BookingFailure.SubscriptionUnavailable => Refuse("Cet abonnement ne peut plus être utilisé pour cette séance."),
            BookingFailure.SingleSessionUnavailable => Refuse("L’option séance unique est indisponible pour cette séance."),
            BookingFailure.ConcurrentChange => Refuse("Les places ou les crédits ont changé. Réessayez."),
            _ => throw new InvalidOperationException("Unknown booking failure.")
        };

    private static IResult Refuse(string error) => Results.Conflict(new { error });

    private static async Task<IResult> GetParticipants(
        int sessionId,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        var participants = await sessionService.GetParticipantsAsync(sessionId, cancellationToken);
        return participants is null ? Results.NotFound() : Results.Ok(participants);
    }

    private static async Task<IResult> UpdateAttendance(
        int sessionId,
        int clientId,
        UpdateAttendanceRequest request,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        if (request.Status is not (AttendanceStatus.Present or AttendanceStatus.Absent))
        {
            return Results.BadRequest(new { error = "Status must be Present or Absent." });
        }

        var updated = await sessionService.UpdateAttendanceAsync(
            sessionId,
            clientId,
            request.Status,
            cancellationToken);

        return updated switch
        {
            UpdateAttendanceStatus.Updated => Results.NoContent(),
            UpdateAttendanceStatus.FutureSession =>
                Results.Conflict(new { code = "attendance_not_allowed_for_future_session" }),
            UpdateAttendanceStatus.SessionNotFound or UpdateAttendanceStatus.ReservationNotFound =>
                Results.NotFound(),
            _ => throw new ArgumentOutOfRangeException(nameof(updated), updated, "Unknown attendance update result.")
        };
    }

    private static async Task<IResult> AddClientToSession(
        int sessionId,
        AddClientToSessionRequest request,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.AddClientToSessionAsync(
            sessionId,
            request.ClientId,
            request.ConfirmOverride,
            cancellationToken);

        return result.Status switch
        {
            AddClientToSessionStatus.Added => Results.Ok(result.Participant),
            AddClientToSessionStatus.SessionNotFound or AddClientToSessionStatus.ClientNotFound =>
                Results.NotFound(),
            AddClientToSessionStatus.SessionUnavailable =>
                Results.Conflict(new { code = "session_unavailable" }),
            AddClientToSessionStatus.AlreadyReserved =>
                Results.Conflict(new { code = "already_reserved" }),
            AddClientToSessionStatus.ConfirmationRequired =>
                Results.Conflict(new { code = "confirmation_required", warnings = result.Warnings }),
            AddClientToSessionStatus.SubscriptionRequired =>
                Results.UnprocessableEntity(new
                {
                    code = "subscription_required",
                    message = "L’ajout est impossible sans abonnement valide associé à la réservation."
                }),
            _ => throw new InvalidOperationException($"Résultat inattendu : {result.Status}.")
        };
    }

    private static async Task<IResult> RemoveClientFromSession(
        int sessionId,
        int clientId,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.RemoveClientFromSessionAsync(
            sessionId,
            clientId,
            cancellationToken);

        return result.Status switch
        {
            RemoveClientFromSessionStatus.Removed => Results.NoContent(),
            RemoveClientFromSessionStatus.SessionNotFound or
                RemoveClientFromSessionStatus.ReservationNotFound => Results.NotFound(),
            RemoveClientFromSessionStatus.SessionUnavailable =>
                Results.Conflict(new { code = "session_unavailable" }),
            RemoveClientFromSessionStatus.ReservationAlreadyCancelled =>
                Results.Conflict(new { code = "reservation_already_cancelled" }),
            RemoveClientFromSessionStatus.AttendanceAlreadyRecorded =>
                Results.Conflict(new { code = "attendance_already_recorded" }),
            _ => throw new InvalidOperationException($"Résultat inattendu : {result.Status}.")
        };
    }

    private static async Task<IResult> CancelSession(
        int sessionId,
        CancelSessionRequest request,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.CancelSessionAsync(
            sessionId,
            request.Reason,
            cancellationToken);

        return result.Status switch
        {
            CancelSessionStatus.Cancelled => Results.NoContent(),
            CancelSessionStatus.SessionNotFound => Results.NotFound(),
            CancelSessionStatus.SessionAlreadyCancelled =>
                Results.Conflict(new { code = "session_already_cancelled" }),
            CancelSessionStatus.SessionStarted =>
                Results.Conflict(new { code = "session_started" }),
            CancelSessionStatus.InvalidReason =>
                Results.BadRequest(new { code = "invalid_cancellation_reason" }),
            _ => throw new InvalidOperationException($"Résultat inattendu : {result.Status}.")
        };
    }
}
