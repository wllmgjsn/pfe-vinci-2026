using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace backend.Endpoints;

public sealed record SubscriptionPlanResponse(
    int Id,
    string Name,
    int SessionCount,
    int ValidityDuration,
    string DurationUnit,
    decimal Price);

public sealed record ActivityPlanResponse(
    int Id,
    string ActivityType,
    string Name,
    int SessionCount,
    int ValidityDuration,
    string DurationUnit,
    decimal Price);

public static class SubscriptionPlanEndpoints
{
    public static IEndpointRouteBuilder MapSubscriptionPlanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/subscription-plans", GetAquabikePlans)
            .AllowAnonymous()
            .WithName("GetAquabikeSubscriptionPlans")
            .WithTags("Subscription plans");

        // Every activity, for the counter sale: staff only.
        endpoints.MapGet("/api/subscription-plans/all", GetAllPlans)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("GetAllSubscriptionPlans")
            .WithTags("Subscription plans");

        return endpoints;
    }

    private static async Task<IResult> GetAllPlans(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var plans = await db.SubscriptionPlans
            .AsNoTracking()
            .Where(plan => plan.IsActive)
            .OrderBy(plan => plan.ActivityType)
            .ThenBy(plan => plan.ValidityDuration *
                (plan.DurationUnit == DurationUnit.Month ? 30 : 7))
            .ThenBy(plan => plan.SessionCount)
            .Select(plan => new ActivityPlanResponse(
                plan.Id,
                plan.ActivityType.ToString(),
                plan.Name,
                plan.SessionCount,
                plan.ValidityDuration,
                plan.DurationUnit.ToString(),
                plan.Price))
            .ToListAsync(cancellationToken);

        return Results.Ok(plans);
    }

    private static async Task<IResult> GetAquabikePlans(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var plans = await db.SubscriptionPlans
            .AsNoTracking()
            .Where(plan => plan.ActivityType == ActivityType.Aquabike && plan.IsActive)
            .OrderBy(plan => plan.ValidityDuration *
                (plan.DurationUnit == DurationUnit.Month ? 30 : 7))
            .ThenBy(plan => plan.SessionCount)
            .Select(plan => new SubscriptionPlanResponse(
                plan.Id,
                plan.Name,
                plan.SessionCount,
                plan.ValidityDuration,
                plan.DurationUnit.ToString(),
                plan.Price))
            .ToListAsync(cancellationToken);

        return Results.Ok(plans);
    }
}