using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PaymentConfirmationStatus { NotFound, NotPending, Activated, AwaitingBooking }

public sealed record PaymentConfirmationResult(PaymentConfirmationStatus Status, Subscription? Subscription = null);

public enum ExtendSubscriptionStatus { NotFound, NotExtendable, InvalidEndDate, InvalidReason, Extended }

public sealed record ExtendSubscriptionResult(ExtendSubscriptionStatus Status, Subscription? Subscription = null);

public enum ManageSubscriptionStatus { NotFound, Invalid, Conflict, Saved }

public sealed record ManageSubscriptionResult(ManageSubscriptionStatus Status, string? Error = null);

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

        var subscription = await LockForClientAsync(clientId, subscriptionId, cancellationToken);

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
        await NotificationCenter.NotifyClientAsync(
            _db, clientId,
            $"Votre abonnement {subscription.Plan.Name} a été prolongé jusqu’au " +
                $"{request.NewEndDate:dd'/'MM'/'yyyy}. Motif : {reason}",
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(ExtendSubscriptionStatus.Extended, subscription);
    }

    public async Task<ManageSubscriptionResult> ManageAsync(
        int clientId, int subscriptionId, string? reason, UpdateSubscriptionRequest? update,
        CancellationToken cancellationToken)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return new(ManageSubscriptionStatus.NotFound);
        }

        var subscription = await LockForClientAsync(clientId, subscriptionId, cancellationToken);
        if (subscription is null || subscription.Status == SubscriptionStatus.Removed)
        {
            return new(ManageSubscriptionStatus.NotFound);
        }
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length > MaxExtensionReasonLength)
        {
            return new(ManageSubscriptionStatus.Invalid, "Le motif ne peut pas dépasser 400 caractères.");
        }
        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Inactive))
        {
            return new(ManageSubscriptionStatus.Conflict, "Cet abonnement ne peut plus être modifié ou supprimé.");
        }

        string message;
        if (update is null)
        {
            var now = DateTime.UtcNow;
            if (await _db.Reservations.AnyAsync(r => r.SubscriptionId == subscription.Id
                && r.Status == ReservationStatus.Confirmed && r.Session.StartsAt > now, cancellationToken))
            {
                return new(ManageSubscriptionStatus.Conflict,
                    "Annulez d’abord les réservations à venir liées à cet abonnement.");
            }

            subscription.Status = SubscriptionStatus.Removed;
            message = $"Votre abonnement « {subscription.Plan.Name} » a été supprimé.";
        }
        else
        {
            if (subscription.Plan.ValidityDuration == 0)
            {
                return new(ManageSubscriptionStatus.Conflict, "Les séances uniques sont liées à leur date de réservation.");
            }

            var start = update.StartDate;
            var end = update.EndDate;
            if ((start is null) != (end is null) || end < start)
            {
                return new(ManageSubscriptionStatus.Invalid,
                    "Renseignez les deux dates, avec une date de fin égale ou postérieure à la date de début.");
            }

            var dates = await SubscriptionPeriod.LoadReservedDatesAsync(_db, [subscription.Id], cancellationToken);
            var reserved = dates[subscription.Id];
            if (update.SessionsUsed is not { } used || used < 0 || used > subscription.Plan.SessionCount)
            {
                return new(ManageSubscriptionStatus.Invalid,
                    $"Le nombre de séances utilisées doit être compris entre 0 et {subscription.Plan.SessionCount}.");
            }
            var secondaryUsed = update.SecondarySessionsUsed ?? subscription.SecondarySessionsUsed;
            var secondaryCapacity = subscription.Plan.SecondarySessionCount;
            var primaryCapacity = subscription.Plan.SessionCount - secondaryCapacity;
            if (subscription.Plan.SecondaryActivityType is null && secondaryUsed != 0)
            {
                return new(ManageSubscriptionStatus.Invalid,
                    "Une formule sans activité secondaire ne peut pas avoir de séances secondaires utilisées.");
            }
            if (secondaryUsed < 0
                || secondaryUsed > secondaryCapacity
                || secondaryUsed > used)
            {
                return new(ManageSubscriptionStatus.Invalid,
                    $"Le nombre de séances utilisées pour {subscription.Plan.SecondaryActivityType} " +
                    $"doit être compris entre 0 et {Math.Min(secondaryCapacity, used)}.");
            }

            var primaryUsed = used - secondaryUsed;
            if (primaryUsed > primaryCapacity)
            {
                return new(ManageSubscriptionStatus.Invalid,
                    $"Le nombre de séances utilisées pour {subscription.Plan.ActivityType} doit être compris entre 0 et {primaryCapacity}.");
            }

            if (used < reserved.Count())
            {
                return new(ManageSubscriptionStatus.Conflict,
                    "Le nombre de séances utilisées doit couvrir les réservations déjà comptabilisées.");
            }

            var reservedByActivity = await _db.Reservations
                .Where(reservation => reservation.SubscriptionId == subscription.Id
                    && reservation.Status != ReservationStatus.Cancelled)
                .GroupBy(reservation => reservation.Session.ActivityType)
                .Select(group => new { ActivityType = group.Key, Count = group.Count() })
                .ToDictionaryAsync(group => group.ActivityType, group => group.Count, cancellationToken);
            var reservedSecondary = subscription.Plan.SecondaryActivityType is { } secondaryActivity
                && reservedByActivity.TryGetValue(secondaryActivity, out var secondaryReservations)
                    ? secondaryReservations
                    : 0;
            if (reservedByActivity.Keys.Any(activity => !subscription.Plan.SupportsActivity(activity)))
            {
                return new(ManageSubscriptionStatus.Conflict,
                    "Une réservation existante concerne une activité absente de cette formule.");
            }
            if (secondaryUsed < reservedSecondary
                || primaryUsed < reservedByActivity.Values.Sum() - reservedSecondary)
            {
                return new(ManageSubscriptionStatus.Conflict,
                    "Les séances utilisées par activité doivent couvrir les réservations déjà comptabilisées.");
            }
            if (reserved.Any(date => start is null || date < start || date > end))
            {
                return new(ManageSubscriptionStatus.Conflict,
                    "La période doit couvrir les séances déjà réservées avec cet abonnement.");
            }

            if (start != subscription.StartDate || end != subscription.EndDate)
            {
                subscription.StartDate = start;
                subscription.EndDate = end;
                subscription.HasCustomPeriod = start is not null;
                subscription.ClosureDays = 0;
            }
            subscription.SessionsUsed = used;
            subscription.SecondarySessionsUsed = secondaryUsed;
            subscription.Status = SubscriptionPeriod.StatusOn(SubscriptionStatus.Inactive,
                subscription.Plan.ValidityDuration, start, SessionGenerator.TodayInBrussels());
            message = $"Votre abonnement « {subscription.Plan.Name} » a été modifié.";
        }

        await NotificationCenter.NotifyClientAsync(
            _db, clientId, trimmedReason.Length == 0 ? message : $"{message} Motif : {trimmedReason}",
            cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(ManageSubscriptionStatus.Saved);
    }

    private async Task<Subscription?> LockForClientAsync(
        int clientId, int subscriptionId, CancellationToken cancellationToken)
    {
        if (!_db.Database.IsRelational())
        {
            return await _db.Subscriptions.Include(s => s.Plan).SingleOrDefaultAsync(
                s => s.Id == subscriptionId && s.ClientId == clientId, cancellationToken);
        }

        var subscription = await _db.Subscriptions
            .FromSqlInterpolated(
                $"SELECT * FROM \"Subscriptions\" WHERE \"Id\" = {subscriptionId} AND \"ClientId\" = {clientId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (subscription is not null)
        {
            await _db.Entry(subscription).Reference(s => s.Plan).LoadAsync(cancellationToken);
        }
        return subscription;
    }

    // Current subscriptions only: not past their end date, with sessions left or not started yet.
    // A one-off session stays listed once booked, until its day has passed.
    // Unused again after a cancellation, it stays listed without a date.
    public async Task<List<SubscriptionResponse>> GetCurrentAsync(
        int clientId, CancellationToken cancellationToken = default, bool includePastPacks = false)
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
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Inactive
                    // A one-off used up by a late cancellation stays listed, as expired.
                    || (s.Status == SubscriptionStatus.Expired && s.Plan.ValidityDuration == 0
                        && _db.Reservations.Any(r => r.SubscriptionId == s.Id
                            && r.Status == ReservationStatus.LateCancelled)))
                && ((includePastPacks && s.Plan.ValidityDuration > 0) || s.EndDate == null || s.EndDate >= today
                    || (s.Plan.ValidityDuration == 0 && s.SessionsUsed < s.Plan.SessionCount))
                && (includePastPacks || s.Plan.ValidityDuration == 0 || s.SessionsUsed < s.Plan.SessionCount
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
                s.Plan.ValidityDuration > 0 && !s.HasCustomPeriod && s.StartDate > today && dates.Count > 0
                    ? SubscriptionPeriod.BookableRange(s.Plan, dates, today, closures)
                    : null;
            var unusedOneOff = s.Plan.ValidityDuration == 0 && s.SessionsUsed < s.Plan.SessionCount;
            return new SubscriptionResponse(
                s.Id,
                s.Plan.ActivityType,
                s.Plan.Name,
                includePastPacks && s.Plan.ValidityDuration > 0 && s.EndDate < today
                    ? SubscriptionStatus.Expired
                    : SubscriptionPeriod.StatusOn(s.Status, s.Plan.ValidityDuration, s.StartDate, today),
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
