using backend.Contracts.Closures;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class ClosureEndpoints
{
    public static IEndpointRouteBuilder MapClosureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/closures")
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithTags("Closures");

        group.MapGet("/", GetByYear);
        group.MapGet("/impact", GetImpact);
        group.MapPost("/", Create);
        group.MapPut("/{id:int}", Update);
        group.MapDelete("/{id:int}", Delete);

        return endpoints;
    }

    private static async Task<IResult> GetByYear(
        ClosureService closureService,
        CancellationToken cancellationToken,
        int? year = null)
    {
        var selectedYear = year ?? SessionGenerator.TodayInBrussels().Year;
        if (selectedYear is < 2000 or > 2100)
        {
            return Results.BadRequest(new { error = "Année invalide." });
        }

        return Results.Ok(await closureService.GetByYearAsync(selectedYear, cancellationToken));
    }

    private static async Task<IResult> GetImpact(
        DateOnly startDate,
        DateOnly endDate,
        ActivityType[]? activityTypes,
        ClosureService closureService,
        CancellationToken cancellationToken)
    {
        if (startDate > endDate)
        {
            return Results.BadRequest(new { error = "La date de début doit précéder ou égaler la date de fin." });
        }

        return Results.Ok(await closureService.GetImpactAsync(startDate, endDate, activityTypes, cancellationToken));
    }

    private static async Task<IResult> Create(
        CreateClosuresRequest request,
        ClosureService closureService,
        CancellationToken cancellationToken) =>
        ToResult(await closureService.CreateAsync(request, cancellationToken), created: true);

    private static async Task<IResult> Update(
        int id,
        ClosureRequest request,
        ClosureService closureService,
        CancellationToken cancellationToken) =>
        ToResult(await closureService.UpdateAsync(id, request, cancellationToken), created: false);

    private static async Task<IResult> Delete(
        int id,
        ClosureService closureService,
        CancellationToken cancellationToken) =>
        await closureService.DeleteAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static IResult ToResult(SaveClosureResult result, bool created)
    {
        if (result.Status != SaveClosureStatus.Saved)
        {
            return result.Status switch
            {
                SaveClosureStatus.NotFound => Results.NotFound(),
                SaveClosureStatus.Conflict => Results.Conflict(new { error = result.Error }),
                _ => Results.BadRequest(new { error = result.Error })
            };
        }

        var body = new
        {
            closures = result.Closures,
            cancelledSessions = result.CancelledSessions,
            notifiedClients = result.NotifiedClients
        };
        return created ? Results.Created($"/api/closures/{result.Closures![0].Id}", body) : Results.Ok(body);
    }
}
