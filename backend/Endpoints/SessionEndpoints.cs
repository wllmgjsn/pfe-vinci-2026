using backend.Services;
using backend.Models;
using backend.Contracts.ScheduledSessions;

namespace backend.Endpoints;

public static class SessionEndpoints 
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/sessions", GetSchedule);

        return endpoints;
    }


    private static async Task<IResult> GetSchedule( SessionService sessionService)
    {
       List<ScheduleSessionResponse> sessions = await sessionService.GetSchedule();     
       return Results.Ok(sessions);
    }


}