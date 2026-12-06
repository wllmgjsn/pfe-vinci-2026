using System.Globalization;
using backend.Contracts.TimeSlots;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class TimeSlotEndpoints
{
    public static IEndpointRouteBuilder MapTimeSlotEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/timeslots")
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithTags("TimeSlots");

        group.MapGet("/", GetAll);
        group.MapPost("/", Create);
        group.MapPut("/{id:int}", Update);
        group.MapDelete("/{id:int}", Delete);

        return endpoints;
    }

    private static async Task<IResult> GetAll(ActivityType activity, TimeSlotService timeSlotService)
        => Results.Ok(await timeSlotService.GetAll(activity));

    private static async Task<IResult> Create(TimeSlotRequest request, TimeSlotService timeSlotService)
    {
        if (!TryValidate(request, out var activity, out var day, out var start, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        if (await timeSlotService.FindOverlap(day, start) is { } overlap)
        {
            return OverlapConflict(overlap);
        }

        var slot = await timeSlotService.Create(activity, day, start);
        return Results.Created($"/api/timeslots/{slot.Id}", slot);
    }

    private static async Task<IResult> Update(int id, TimeSlotRequest request, TimeSlotService timeSlotService)
    {
        if (!TryValidate(request, out var activity, out var day, out var start, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        if (await timeSlotService.FindOverlap(day, start, id) is { } overlap)
        {
            return OverlapConflict(overlap);
        }

        var slot = await timeSlotService.Update(id, activity, day, start);
        return slot is null ? Results.NotFound() : Results.Ok(slot);
    }

    private static async Task<IResult> Delete(int id, TimeSlotService timeSlotService)
        => await timeSlotService.Delete(id) ? Results.NoContent() : Results.NotFound();

    private static IResult OverlapConflict(TimeSlot overlap)
    {
        var dayName = CultureInfo.GetCultureInfo("fr-BE").DateTimeFormat.GetDayName(overlap.DayOfWeek);
        return Results.Conflict(new
        {
            error = $"Ce créneau chevauche {overlap.ActivityType} le {dayName} à {overlap.StartTime:HH\\:mm}."
        });
    }

    private static bool TryValidate(
        TimeSlotRequest request,
        out ActivityType activity,
        out DayOfWeek day,
        out TimeOnly start,
        out Dictionary<string, string[]> errors)
    {
        errors = [];
        activity = request.ActivityType ?? default;
        day = request.DayOfWeek ?? default;
        start = default;

        if (request.ActivityType is null || !Enum.IsDefined(activity))
        {
            errors["activityType"] = ["L’activité est obligatoire."];
        }

        if (request.DayOfWeek is null || !Enum.IsDefined(day))
        {
            errors["dayOfWeek"] = ["Le jour est obligatoire."];
        }

        if (!TimeOnly.TryParseExact(request.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
        {
            errors["startTime"] = ["L’heure doit être au format HH:mm."];
        }

        return errors.Count == 0;
    }
}
