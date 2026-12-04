using backend.Services;
using backend.Models;
using backend.Contracts.ScheduledSessions;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class SessionEndpoints 
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/sessions", GetSchedule);
        endpoints.MapGet("/api/sessions/{id:int}/participants", GetParticipants)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" });

        return endpoints;
    }


    private static async Task<IResult> GetSchedule( SessionService sessionService)
    {
       List<ScheduleSessionResponse> sessions = await sessionService.GetSchedule();     
       return Results.Ok(sessions);
    }

    private static async Task<IResult> GetParticipants(
        int id,
        SessionService sessionService,
        CancellationToken cancellationToken)
    {
        var participants = await sessionService.GetParticipantsAsync(id, cancellationToken);
        return participants is null ? Results.NotFound() : Results.Ok(participants);
    }

}