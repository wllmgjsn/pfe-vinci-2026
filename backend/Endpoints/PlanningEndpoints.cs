using backend.Contracts.Planning;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class PlanningEndpoints
{
    /// <summary>Maximum number of weeks generated at once.</summary>
    public const int MaxWeeks = 12;

    public static IEndpointRouteBuilder MapPlanningEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/planning")
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithTags("Planning");

        group.MapGet("/proposal", Propose);
        group.MapGet("/coverage", GetCoverage);
        group.MapPost("/", Save);

        return endpoints;
    }

    private static async Task<IResult> GetCoverage(
        PlanningCoverageService coverageService,
        CancellationToken cancellationToken) =>
        Results.Ok(await coverageService.GetCoverageAsync(cancellationToken));

    private static async Task<IResult> Propose(
        SessionGenerator generator,
        CancellationToken cancellationToken,
        int weeks = 4)
    {
        if (weeks is < 1 or > MaxWeeks)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["weeks"] = [$"Entre 1 et {MaxWeeks} semaines."]
            });
        }

        return Results.Ok(await generator.ProposeAsync(weeks, cancellationToken));
    }

    private static async Task<IResult> Save(
        SavePlanningRequest request,
        SessionGenerator generator,
        CancellationToken cancellationToken)
    {
        if (request.From is not { } from || request.To is not { } to)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["period"] = ["La période (from, to) est obligatoire."]
            });
        }

        if (to > from.AddDays(MaxWeeks * 7 - 1))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["to"] = [$"La période ne peut pas dépasser {MaxWeeks} semaines."]
            });
        }

        var result = await generator.SaveAsync(from, to, request.Sessions ?? [], cancellationToken);

        if (result.Error is not null)
        {
            return result.IsConflict
                ? Results.Conflict(new { error = result.Error })
                : Results.BadRequest(new { error = result.Error });
        }

        return Results.Ok(new { created = result.Created });
    }
}
