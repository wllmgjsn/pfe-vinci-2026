using System.Security.Claims;
using backend.Contracts.Notifications;
using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.Endpoints;

public static class NotificationEndpoints
{
    private const int MaxNotifications = 50;

    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/notifications/me", GetMine)
            .RequireAuthorization()
            .WithName("GetMyNotifications")
            .WithTags("Notifications");

        return endpoints;
    }

    // Newest first, for any signed-in user.
    private static async Task<IResult> GetMine(
        AppDbContext db, HttpContext context, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Results.Unauthorized();
        }

        var notifications = await db.Notifications
            .AsNoTracking()
            .Where(notification => notification.RecipientId == userId)
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Take(MaxNotifications)
            .Select(notification => new NotificationResponse(
                notification.Id, notification.Message, notification.CreatedAt))
            .ToListAsync(cancellationToken);

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new MyNotificationsResponse(userId, notifications));
    }
}