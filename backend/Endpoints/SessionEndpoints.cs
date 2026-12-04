using backend.Contracts.ScheduledSessions;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/sessions", GetSchedule);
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

        return endpoints;
    }

    private static async Task<IResult> GetSchedule(SessionService sessionService)
    {
        List<ScheduleSessionResponse> sessions = await sessionService.GetSchedule();
        return Results.Ok(sessions);
    }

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

        return updated ? Results.NoContent() : Results.NotFound();
    }
}