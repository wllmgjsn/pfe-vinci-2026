using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PaymentConfirmationStatus { NotFound, NotPending, Activated, Queued }

public sealed record PaymentConfirmationResult(PaymentConfirmationStatus Status, Subscription? Subscription = null);

public class SubscriptionService
{
    private readonly AppDbContext _db;
    public SubscriptionService(AppDbContext db) { _db = db; }

    // Current subscriptions only: not expired, not past their end date, with sessions left.
    // A one-off session stays listed once booked, until its day has passed.
    public async Task<List<SubscriptionResponse>> GetCurrentAsync(int clientId, CancellationToken cancellationToken = default)
    {
        var today = SessionGenerator.TodayInBrussels();

        // A waiting pack may have to start before being listed.
        foreach (var activityType in Enum.GetValues<ActivityType>())
        {
            await SubscriptionQueue.PromoteNextAsync(_db, clientId, activityType, today, cancellationToken);
        }

        return await _db.Subscriptions
            .AsNoTracking()
            .Where(s => s.ClientId == clientId
                && s.Status != SubscriptionStatus.Expired
                && s.Status != SubscriptionStatus.PendingPayment
                && (s.EndDate == null || s.EndDate >= today)
                && (s.Plan.ValidityDuration == 0 || s.SessionsUsed < s.Plan.SessionCount))
            .OrderBy(s => s.StartDate == null)
            .ThenBy(s => s.StartDate)
            .ThenBy(s => s.PurchasedAt)
            .Select(s => new SubscriptionResponse(
                s.Id,
                s.Plan.ActivityType,
                s.Plan.Name,
                s.Status,
                s.StartDate,
                s.EndDate,
                s.Plan.SessionCount,
                s.Plan.SessionCount - s.SessionsUsed,
                s.Plan.ValidityDuration,
                s.Plan.ValidityDuration != 0 ? null : _db.Reservations
                    .Where(r => r.SubscriptionId == s.Id && r.Status != ReservationStatus.Cancelled)
                    .Select(r => (DateTime?)r.Session.StartsAt)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);
    }

    // Called once paid (simulated payment now, Stripe webhook later). Only changes a PendingPayment.
    public async Task<PaymentConfirmationResult> ConfirmPaymentAsync(int subscriptionId, CancellationToken cancellationToken = default)
    {
        var subscription = await _db.Subscriptions
            .Include(s => s.Plan)
            .SingleOrDefaultAsync(s => s.Id == subscriptionId, cancellationToken);

        if (subscription is null)
        {
            return new(PaymentConfirmationStatus.NotFound);
        }

        if (subscription.Status != SubscriptionStatus.PendingPayment)
        {
            return new(PaymentConfirmationStatus.NotPending, subscription);
        }

        // The purchase counts from the payment, which also sets its place in the queue.
        subscription.PurchasedAt = DateTime.UtcNow;

        // One-off session: its date is set at purchase, it never waits.
        if (subscription.Plan.ValidityDuration == 0)
        {
            subscription.Status = SubscriptionStatus.Active;
            await _db.SaveChangesAsync(cancellationToken);
            return new(PaymentConfirmationStatus.Activated, subscription);
        }

        var today = SessionGenerator.TodayInBrussels();
        var activityType = subscription.Plan.ActivityType;

        // Start an older waiting pack first so the new one does not jump the queue.
        await SubscriptionQueue.PromoteNextAsync(_db, subscription.ClientId, activityType, today, cancellationToken);

        if (await SubscriptionQueue.HasUsablePackAsync(_db, subscription.ClientId, activityType, today, cancellationToken))
        {
            subscription.Status = SubscriptionStatus.Upcoming;
            subscription.StartDate = null;
            subscription.EndDate = null;
            await _db.SaveChangesAsync(cancellationToken);
            return new(PaymentConfirmationStatus.Queued, subscription);
        }

        SubscriptionQueue.Activate(subscription, today);
        await _db.SaveChangesAsync(cancellationToken);
        return new(PaymentConfirmationStatus.Activated, subscription);
    }
}
