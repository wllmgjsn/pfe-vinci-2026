using backend.Data;
using backend.Contracts.Subscriptions;
using backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace backend.Endpoints;

public sealed record ActivityPlanResponse(
    int Id,
    string ActivityType,
    string Name,
    int SessionCount,
    int ValidityDuration,
    string DurationUnit,
    decimal Price,
    string? SecondaryActivityType = null,
    int SecondarySessionCount = 0,
    bool IsActive = true);

public static class SubscriptionPlanEndpoints
{
    public static IEndpointRouteBuilder MapSubscriptionPlanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/subscription-plans", GetAllPlans)
            .AllowAnonymous()
            .WithName("GetSubscriptionPlans")
            .WithTags("Subscription plans");

        // Every activity, for the counter sale: staff only.
        endpoints.MapGet("/api/subscription-plans/all", GetAllPlans)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("GetAllSubscriptionPlans")
            .WithTags("Subscription plans");

        endpoints.MapGet("/api/admin/subscription-plans", GetManagedPlans)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin}" })
            .WithName("GetManagedSubscriptionPlans")
            .WithTags("Subscription plans");

        endpoints.MapPost("/api/admin/subscription-plans", CreatePlan)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin}" })
            .WithName("CreateSubscriptionPlan")
            .WithTags("Subscription plans");

        endpoints.MapDelete("/api/admin/subscription-plans/{id:int}", DeactivatePlan)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin}" })
            .WithName("DeactivateSubscriptionPlan")
            .WithTags("Subscription plans");

        return endpoints;
    }

    private static async Task<IResult> GetAllPlans(
        AppDbContext db,
        CancellationToken cancellationToken)
        => await GetPlans(db, includeInactive: false, cancellationToken);

    private static async Task<IResult> GetManagedPlans(
        AppDbContext db,
        CancellationToken cancellationToken)
        => await GetPlans(db, includeInactive: true, cancellationToken);

    private static async Task<IResult> GetPlans(
        AppDbContext db,
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var plans = await db.SubscriptionPlans
            .AsNoTracking()
            .Where(plan => includeInactive || plan.IsActive)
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
                plan.Price,
                plan.SecondaryActivityType == null ? null : plan.SecondaryActivityType.ToString(),
                plan.SecondarySessionCount,
                plan.IsActive))
            .ToListAsync(cancellationToken);

        return Results.Ok(plans);
    }

    private static async Task<IResult> CreatePlan(
        SubscriptionPlanRequest request,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var validation = Validate(request);
        if (validation is not null)
        {
            return Results.ValidationProblem(validation);
        }

        var plan = new SubscriptionPlan
        {
            ActivityType = request.ActivityType,
            SecondaryActivityType = request.SecondaryActivityType,
            Name = request.Name.Trim(),
            Price = request.Price,
            SessionCount = request.SessionCount,
            SecondarySessionCount = request.SecondarySessionCount,
            ValidityDuration = request.ValidityDuration,
            DurationUnit = request.DurationUnit
        };
        db.SubscriptionPlans.Add(plan);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/subscription-plans/{plan.Id}", ToResponse(plan));
    }

    private static async Task<IResult> DeactivatePlan(
        int id,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var plan = await db.SubscriptionPlans.SingleOrDefaultAsync(
            item => item.Id == id, cancellationToken);
        if (plan is null)
        {
            return Results.NotFound();
        }

        plan.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static Dictionary<string, string[]>? Validate(SubscriptionPlanRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100)
        {
            errors["name"] = ["Le nom est obligatoire et ne peut pas dépasser 100 caractères."];
        }
        if (request.Price is < 0 or > 9999.99m || decimal.Round(request.Price, 2) != request.Price)
        {
            errors["price"] = ["Le prix doit être compris entre 0 et 9999,99 € avec au maximum deux décimales."];
        }
        if (request.SessionCount < 1)
        {
            errors["sessionCount"] = ["Le nombre de séances doit être supérieur à zéro."];
        }
        if (request.ValidityDuration < 0)
        {
            errors["validityDuration"] = ["La durée de validité ne peut pas être négative."];
        }
        if (request.ValidityDuration == 0 && request.SessionCount != 1)
        {
            errors["sessionCount"] = ["Une séance unique doit contenir exactement un crédit."];
        }
        if (!Enum.IsDefined(request.ActivityType))
        {
            errors["activityType"] = ["L’activité principale est invalide."];
        }
        if (!Enum.IsDefined(request.DurationUnit))
        {
            errors["durationUnit"] = ["L’unité de validité est invalide."];
        }
        if (request.SecondaryActivityType is null)
        {
            if (request.SecondarySessionCount != 0)
            {
                errors["secondarySessionCount"] = ["Le nombre de séances secondaires doit être nul sans seconde activité."];
            }
        }
        else if (!Enum.IsDefined(request.SecondaryActivityType.Value)
            || request.SecondaryActivityType == request.ActivityType
            || request.SecondarySessionCount < 1
            || request.SecondarySessionCount >= request.SessionCount
            || request.ValidityDuration == 0)
        {
            errors["secondaryActivityType"] =
                ["Une formule mixte doit proposer deux activités différentes et des crédits positifs pour chacune."];
        }

        return errors.Count == 0 ? null : errors;
    }

    private static ActivityPlanResponse ToResponse(SubscriptionPlan plan) =>
        new(
            plan.Id,
            plan.ActivityType.ToString(),
            plan.Name,
            plan.SessionCount,
            plan.ValidityDuration,
            plan.DurationUnit.ToString(),
            plan.Price,
            plan.SecondaryActivityType?.ToString(),
            plan.SecondarySessionCount,
            plan.IsActive);
}