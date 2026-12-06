using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

// A new pack waits (Upcoming) until the current one has ended.
public static class SubscriptionQueue
{
    // Activates the oldest waiting pack once the client has no usable pack left.
    public static async Task<Subscription?> PromoteNextAsync(
        AppDbContext db,
        int clientId,
        ActivityType activityType,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (await HasUsablePackAsync(db, clientId, activityType, today, cancellationToken))
        {
            return null;
        }

        var next = await db.Subscriptions
            .Include(subscription => subscription.Plan)
            .Where(subscription =>
                subscription.ClientId == clientId &&
                subscription.Status == SubscriptionStatus.Upcoming &&
                subscription.Plan.ActivityType == activityType)
            .OrderBy(subscription => subscription.PurchasedAt)
            .ThenBy(subscription => subscription.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (next is null)
        {
            return null;
        }

        Activate(next, today);
        await db.SaveChangesAsync(cancellationToken);
        return next;
    }

    // Usable = active, not expired, credits left. One-off sessions are not packs.
    public static Task<bool> HasUsablePackAsync(
        AppDbContext db,
        int clientId,
        ActivityType activityType,
        DateOnly today,
        CancellationToken cancellationToken) =>
        db.Subscriptions.AnyAsync(subscription =>
                subscription.ClientId == clientId &&
                subscription.Status == SubscriptionStatus.Active &&
                subscription.Plan.ActivityType == activityType &&
                subscription.Plan.ValidityDuration > 0 &&
                subscription.EndDate != null &&
                subscription.EndDate >= today &&
                subscription.SessionsUsed < subscription.Plan.SessionCount,
            cancellationToken);

    public static void Activate(Subscription subscription, DateOnly startDate)
    {
        subscription.Status = SubscriptionStatus.Active;
        subscription.StartDate = startDate;
        subscription.EndDate = ComputeEndDate(subscription.Plan, startDate);
    }

    // Same formula as the seed.
    public static DateOnly ComputeEndDate(SubscriptionPlan plan, DateOnly startDate) =>
        plan.DurationUnit == DurationUnit.Week
            ? startDate.AddDays(7 * plan.ValidityDuration)
            : startDate.AddMonths(plan.ValidityDuration);
}