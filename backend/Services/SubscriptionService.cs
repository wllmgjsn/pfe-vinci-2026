using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PaymentConfirmationStatus { NotFound, NotPending, Activated, AwaitingBooking }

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
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return new(ExtendSubscriptionStatus.NotFound);
        }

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
        // Only a started pack has fixed dates that can be extended.
        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Inactive)
            || subscription.Plan.ValidityDuration <= 0
            || subscription.StartDate is null
            || subscription.StartDate > today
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
        subscription.Status = SubscriptionStatus.Active;
        _db.Notifications.Add(new Notification
        {
            RecipientId = clientId,
            Message = $"Votre abonnement {subscription.Plan.Name} a été prolongé jusqu’au " +
                $"{request.NewEndDate:dd'/'MM'/'yyyy}. Motif : {reason}"
        });

        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(ExtendSubscriptionStatus.Extended, subscription);
    }

    // Current subscriptions only: not past their end date, with sessions left or not started yet.
    // A one-off session stays listed once booked, until its day has passed.
    // Unused again after a cancellation, it stays listed without a date.
    public async Task<List<SubscriptionResponse>> GetCurrentAsync(int clientId, CancellationToken cancellationToken = default)
    {
        var clientCanUseSubscriptions = await _db.Users.AnyAsync(
            user => user.Id == clientId && user.Role == Role.Client
                && user.IsActive && !user.IsAnonymized,
            cancellationToken);
        if (!clientCanUseSubscriptions)
        {
            return [];
        }

        var today = SessionGenerator.TodayInBrussels();

        var subscriptions = await _db.Subscriptions
            .AsNoTracking()
            .Include(s => s.Plan)
            .Where(s => s.ClientId == clientId
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Inactive)
                && (s.EndDate == null || s.EndDate >= today
                    || (s.Plan.ValidityDuration == 0 && s.SessionsUsed < s.Plan.SessionCount))
                && (s.Plan.ValidityDuration == 0 || s.SessionsUsed < s.Plan.SessionCount
                    || s.StartDate == null || s.StartDate > today))
            .OrderBy(s => s.StartDate == null)
            .ThenBy(s => s.StartDate)
            .ThenBy(s => s.PurchasedAt)
            .ToListAsync(cancellationToken);

        var ids = subscriptions.Select(s => s.Id).ToList();
        var reservedDates = await SubscriptionPeriod.LoadReservedDatesAsync(_db, ids, cancellationToken);
        var oneOffStarts = (await _db.Reservations
                .AsNoTracking()
                .Where(r => ids.Contains(r.SubscriptionId) && r.Status != ReservationStatus.Cancelled
                    && r.Subscription.Plan.ValidityDuration == 0)
                .Select(r => new { r.SubscriptionId, r.Session.StartsAt })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.SubscriptionId, r => r.StartsAt);

        var closures = await ClosureCalendar.LoadAsync(_db, cancellationToken);
        return subscriptions.Select(s =>
        {
            var dates = reservedDates[s.Id].ToList();
            (DateOnly From, DateOnly Until)? bookable =
                s.Plan.ValidityDuration > 0 && s.StartDate > today && dates.Count > 0
                    ? SubscriptionPeriod.BookableRange(s.Plan, dates, today, closures)
                    : null;
            var unusedOneOff = s.Plan.ValidityDuration == 0 && s.SessionsUsed < s.Plan.SessionCount;
            return new SubscriptionResponse(
                s.Id,
                s.Plan.ActivityType,
                s.Plan.Name,
                SubscriptionPeriod.StatusOn(s.Status, s.Plan.ValidityDuration, s.StartDate, today),
                unusedOneOff ? null : s.StartDate,
                unusedOneOff ? null : s.EndDate,
                s.Plan.SessionCount,
                s.Plan.SessionCount - s.SessionsUsed,
                s.Plan.ValidityDuration,
                oneOffStarts[s.Id].Select(start => (DateTime?)start).FirstOrDefault(),
                bookable?.From,
                bookable?.Until,
                s.ClosureDays,
                ActivityBalances(s));
        }).ToList();
    }

    public static IReadOnlyList<SubscriptionActivityBalance> ActivityBalances(Subscription subscription)
    {
        var plan = subscription.Plan;
        var balances = new List<SubscriptionActivityBalance>
        {
            new(
                plan.ActivityType,
                plan.SessionCountFor(plan.ActivityType),
                subscription.RemainingSessionsFor(plan.ActivityType))
        };
        if (plan.SecondaryActivityType is { } secondary)
        {
            balances.Add(new(
                secondary,
                plan.SessionCountFor(secondary),
                subscription.RemainingSessionsFor(secondary)));
        }

        return balances;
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

        // The purchase counts from the payment: the oldest pack is used first.
        subscription.PurchasedAt = DateTime.UtcNow;

        // One-off session: its date is set at purchase.
        if (subscription.Plan.ValidityDuration == 0)
        {
            subscription.Status = SubscriptionStatus.Active;
            await _db.SaveChangesAsync(cancellationToken);
            return new(PaymentConfirmationStatus.Activated, subscription);
        }

        // A pack has no dates until a session is booked with it.
        subscription.Status = SubscriptionStatus.Inactive;
        subscription.StartDate = null;
        subscription.EndDate = null;
        await _db.SaveChangesAsync(cancellationToken);
        return new(PaymentConfirmationStatus.AwaitingBooking, subscription);
    }
}
