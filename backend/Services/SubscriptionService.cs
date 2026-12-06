using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PaymentConfirmationStatus { NotFound, NotPending, Activated, Queued }

public sealed record PaymentConfirmationResult(PaymentConfirmationStatus Status, Subscription? Subscription = null);

public enum ExtendSubscriptionStatus { NotFound, NotExtendable, InvalidEndDate, InvalidReason, Extended }

public sealed record ExtendSubscriptionResult(ExtendSubscriptionStatus Status, Subscription? Subscription = null);

public class SubscriptionService
{
    private const int MaxExtensionReasonLength = 400;
    private readonly AppDbContext _db;
    public SubscriptionService(AppDbContext db) { _db = db; }

    public async Task<ExtendSubscriptionResult> ExtendAsync(
        int clientId,
        int subscriptionId,
        ExtendSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        Subscription? subscription;
        if (_db.Database.IsRelational())
        {
            subscription = await _db.Subscriptions
                .FromSqlInterpolated(
                    $"SELECT * FROM \"Subscriptions\" WHERE \"Id\" = {subscriptionId} AND \"ClientId\" = {clientId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (subscription is not null)
            {
                await _db.Entry(subscription).Reference(item => item.Plan).LoadAsync(cancellationToken);
            }
        }
        else
        {
            subscription = await _db.Subscriptions
                .Where(item => item.Id == subscriptionId && item.ClientId == clientId)
                .Include(item => item.Plan)
                .SingleOrDefaultAsync(cancellationToken);
        }

        if (subscription is null)
        {
            return new(ExtendSubscriptionStatus.NotFound);
        }

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > MaxExtensionReasonLength)
        {
            return new(ExtendSubscriptionStatus.InvalidReason, subscription);
        }
        var reason = request.Reason.Trim();

        var today = SessionGenerator.TodayInBrussels();
        if (subscription.Status != SubscriptionStatus.Active
            || subscription.Plan.ValidityDuration <= 0
            || subscription.StartDate is null
            || subscription.EndDate is null
            || subscription.EndDate <= subscription.StartDate
            || subscription.EndDate < today
            || subscription.SessionsUsed >= subscription.Plan.SessionCount)
        {
            return new(ExtendSubscriptionStatus.NotExtendable, subscription);
        }

        if (request.NewEndDate <= subscription.EndDate)
        {
            return new(ExtendSubscriptionStatus.InvalidEndDate, subscription);
        }

        subscription.EndDate = request.NewEndDate;
        _db.Notifications.Add(new Notification
        {
            RecipientId = clientId,
            Message = $"Votre abonnement {subscription.Plan.ActivityType} a été prolongé jusqu’au " +
                $"{request.NewEndDate:dd/MM/yyyy}. Motif : {reason}"
        });

        // Upcoming packs have no fixed dates: SubscriptionQueue will activate them only
        // when this pack is no longer usable, so extending its end date preserves the queue.
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(ExtendSubscriptionStatus.Extended, subscription);
    }

    // Current subscriptions only: not expired, not past their end date, with sessions left.
    public async Task<List<SubscriptionResponse>> GetCurrentAsync(int clientId, CancellationToken cancellationToken = default)
    {
        return await GetSubscriptionsAsync(clientId, includePendingPayment: false, cancellationToken);
    }

    public async Task<List<SubscriptionResponse>> GetOverviewAsync(
        int clientId,
        CancellationToken cancellationToken = default)
    {
        return await GetSubscriptionsAsync(clientId, includePendingPayment: true, cancellationToken);
    }

    private async Task<List<SubscriptionResponse>> GetSubscriptionsAsync(
        int clientId,
        bool includePendingPayment,
        CancellationToken cancellationToken)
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
                && (includePendingPayment || s.Status != SubscriptionStatus.PendingPayment)
                && (s.EndDate == null || s.EndDate >= today)
                && s.SessionsUsed < s.Plan.SessionCount)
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
                s.Plan.SessionCount - s.SessionsUsed))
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
