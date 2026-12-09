using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

// A paid subscription and the days of the sessions booked with it.
public sealed record BookingCandidate(Subscription Subscription, IReadOnlyList<DateOnly> ReservedDates);

// The period a subscription would have once the session is booked with it.
public sealed record SubscriptionFit(
    BookingCandidate Candidate, DateOnly StartDate, DateOnly EndDate, bool ChangesDates);

// Covering: bookable without touching any date. Moves: booking would set or move the period.
public sealed record BookingChoice(
    SubscriptionFit? Covering, IReadOnlyList<SubscriptionFit> Moves, BookingFailure? Failure);

// A pack starts on the day of its earliest booked session. Until that day is reached the period
// follows the reservations: it only has to be long enough to hold all of them.
// Closed days do not count in the validity.
// A one-off whose reservation was cancelled with its credit back can be used for any other session.
public static class SubscriptionPeriod
{
    public static DateOnly ComputeEndDate(SubscriptionPlan plan, DateOnly startDate) =>
        plan.DurationUnit == DurationUnit.Week
            ? startDate.AddDays(7 * plan.ValidityDuration)
            : startDate.AddMonths(plan.ValidityDuration);

    // The end date once the closed days of the period are added.
    public static DateOnly EndDateOf(SubscriptionPlan plan, DateOnly startDate, ClosureCalendar closures) =>
        closures.Extend(PlanActivities(plan), startDate, ComputeEndDate(plan, startDate));

    public static ActivityType[] PlanActivities(SubscriptionPlan plan) =>
        plan.SecondaryActivityType is { } secondary
            ? [plan.ActivityType, secondary]
            : [plan.ActivityType];

    // A pack is active once its first session day is reached. A one-off keeps its stored status.
    public static SubscriptionStatus StatusOn(
        SubscriptionStatus status, int validityDuration, DateOnly? startDate, DateOnly today)
    {
        if (validityDuration == 0 || status is not (SubscriptionStatus.Active or SubscriptionStatus.Inactive))
        {
            return status;
        }

        return startDate <= today ? SubscriptionStatus.Active : SubscriptionStatus.Inactive;
    }

    // Days that can still be booked with a pack that has reservations but has not started.
    public static (DateOnly From, DateOnly Until) BookableRange(
        SubscriptionPlan plan, IReadOnlyCollection<DateOnly> reservedDates, DateOnly today,
        ClosureCalendar closures)
    {
        var last = reservedDates.Max();
        var from = plan.DurationUnit == DurationUnit.Week
            ? last.AddDays(-7 * plan.ValidityDuration)
            : last.AddMonths(-plan.ValidityDuration);

        // Months have different lengths: settle on the earliest start that still reaches the last day.
        while (EndDateOf(plan, from, closures) < last) from = from.AddDays(1);
        while (from > today && EndDateOf(plan, from.AddDays(-1), closures) >= last) from = from.AddDays(-1);

        return (from < today ? today : from, EndDateOf(plan, reservedDates.Min(), closures));
    }

    // null: this subscription cannot take a session on that day.
    public static SubscriptionFit? Fit(
        BookingCandidate candidate, ActivityType activity, DateOnly date, DateOnly today,
        ClosureCalendar closures)
    {
        var subscription = candidate.Subscription;
        var plan = subscription.Plan;

        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Inactive)
            || subscription.RemainingSessionsFor(activity) <= 0)
        {
            return null;
        }

        if (plan.ValidityDuration == 0)
        {
            return new(candidate, date, date,
                ChangesDates: subscription.StartDate != date || subscription.EndDate != date);
        }

        if (subscription.StartDate <= date && subscription.EndDate >= date)
        {
            return new(candidate, subscription.StartDate.Value, subscription.EndDate.Value, ChangesDates: false);
        }

        // A started pack or an admin-defined period never moves.
        if (subscription.HasCustomPeriod || subscription.StartDate <= today)
        {
            return null;
        }

        var dates = candidate.ReservedDates.Append(date).ToList();
        var start = dates.Min();
        var end = EndDateOf(plan, start, closures);
        return dates.Max() <= end ? new(candidate, start, end, ChangesDates: true) : null;
    }

    // The unused one-offs for this activity, oldest first.
    public static IEnumerable<BookingCandidate> UnusedOneOffs(
        IEnumerable<BookingCandidate> candidates, ActivityType activity) =>
        candidates
            .Where(c => c.Subscription.Plan.ActivityType == activity && c.Subscription.Plan.ValidityDuration == 0
                && c.Subscription.SessionsUsed < c.Subscription.Plan.SessionCount)
            .OrderBy(c => c.Subscription.PurchasedAt)
            .ThenBy(c => c.Subscription.Id);

    // Packs only: a one-off is used on request, see UnusedOneOffs.
    public static BookingChoice Choose(
        IEnumerable<BookingCandidate> candidates, ActivityType activity, DateOnly date, DateOnly today,
        ClosureCalendar closures)
    {
        var matching = candidates
            .Where(c => c.Subscription.Plan.SupportsActivity(activity) && c.Subscription.Plan.ValidityDuration > 0)
            .ToList();
        var fits = matching.Select(c => Fit(c, activity, date, today, closures))
            .OfType<SubscriptionFit>().ToList();

        var covering = fits.Where(f => !f.ChangesDates)
            .OrderBy(f => f.EndDate)
            .ThenBy(f => f.Candidate.Subscription.PurchasedAt)
            .ThenBy(f => f.Candidate.Subscription.Id)
            .FirstOrDefault();

        // Identical untouched packs are no real choice: only the oldest one is offered.
        var moves = fits.Where(f => f.ChangesDates)
            .OrderBy(f => f.Candidate.Subscription.PurchasedAt)
            .ThenBy(f => f.Candidate.Subscription.Id)
            .DistinctBy(f => IsUntouched(f.Candidate)
                ? (f.Candidate.Subscription.PlanId, 0)
                : (f.Candidate.Subscription.PlanId, f.Candidate.Subscription.Id))
            .ToList();

        BookingFailure? failure = fits.Count > 0 ? null
            : matching.Count == 0 ? BookingFailure.NoActiveSubscription
            : matching.All(c => c.Subscription.RemainingSessionsFor(activity) <= 0)
                ? BookingFailure.NoCredits
                : BookingFailure.OutsideValidity;

        return new(covering, moves, failure);
    }

    // Paid and not past its end date, or an unused one-off whatever its former day.
    public static async Task<List<BookingCandidate>> LoadCandidatesAsync(
        AppDbContext db, int clientId, DateOnly today, CancellationToken cancellationToken)
    {
        var subscriptions = await db.Subscriptions
            .AsNoTracking()
            .Include(s => s.Plan)
            .Where(s => s.ClientId == clientId
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Inactive)
                && (s.EndDate == null || s.EndDate >= today
                    || (s.Plan.ValidityDuration == 0 && s.SessionsUsed < s.Plan.SessionCount)))
            .ToListAsync(cancellationToken);

        var reserved = await LoadReservedDatesAsync(
            db, subscriptions.Select(s => s.Id).ToList(), cancellationToken);

        return subscriptions.Select(s => new BookingCandidate(s, reserved[s.Id].ToList())).ToList();
    }

    public static async Task<ILookup<int, DateOnly>> LoadReservedDatesAsync(
        AppDbContext db, IReadOnlyCollection<int> subscriptionIds, CancellationToken cancellationToken)
    {
        var reservations = await db.Reservations
            .AsNoTracking()
            .Where(r => subscriptionIds.Contains(r.SubscriptionId) && r.Status != ReservationStatus.Cancelled)
            .Select(r => new { r.SubscriptionId, r.Session.StartsAt })
            .ToListAsync(cancellationToken);

        return reservations.ToLookup(r => r.SubscriptionId, r => SessionGenerator.DateInBrussels(r.StartsAt));
    }

    // Sets the period decided at booking time.
    public static void Apply(Subscription subscription, SubscriptionFit fit, DateOnly today)
    {
        if (!fit.ChangesDates)
        {
            return;
        }

        subscription.StartDate = fit.StartDate;
        subscription.EndDate = fit.EndDate;
        subscription.ClosureDays =
            fit.EndDate.DayNumber - ComputeEndDate(subscription.Plan, fit.StartDate).DayNumber;
        subscription.Status = StatusOn(
            SubscriptionStatus.Inactive, subscription.Plan.ValidityDuration, fit.StartDate, today);
    }

    // After a cancellation, a pack whose first day is not past follows its remaining reservations.
    // The cancelled reservations may not be saved yet, so their status is read from the tracker.
    public static async Task RecomputeAfterCancellationAsync(
        AppDbContext db, Subscription subscription, CancellationToken cancellationToken)
    {
        await db.Entry(subscription).Reference(s => s.Plan).LoadAsync(cancellationToken);
        var plan = subscription.Plan;
        var today = SessionGenerator.TodayInBrussels();
        if (subscription.Status == SubscriptionStatus.Removed || subscription.HasCustomPeriod
            || plan.ValidityDuration == 0
            || subscription.StartDate is not { } startDate
            || startDate < today
            // An end date changed by an admin is kept.
            || subscription.EndDate?.AddDays(-subscription.ClosureDays) != ComputeEndDate(plan, startDate))
        {
            return;
        }

        var reservations = await db.Reservations
            .Include(r => r.Session)
            .Where(r => r.SubscriptionId == subscription.Id)
            .ToListAsync(cancellationToken);
        var dates = reservations
            .Where(r => r.Status != ReservationStatus.Cancelled)
            .Select(r => SessionGenerator.DateInBrussels(r.Session.StartsAt))
            .ToList();

        subscription.StartDate = dates.Count == 0 ? null : dates.Min();
        var closures = await ClosureCalendar.LoadAsync(db, cancellationToken);
        subscription.EndDate = subscription.StartDate is { } first ? EndDateOf(plan, first, closures) : null;
        subscription.ClosureDays = subscription.StartDate is { } day
            ? subscription.EndDate!.Value.DayNumber - ComputeEndDate(plan, day).DayNumber
            : 0;
        subscription.Status = StatusOn(
            SubscriptionStatus.Inactive, plan.ValidityDuration, subscription.StartDate, today);
    }

    // Brings the end dates in line with the saved closures, which may just have been added,
    // changed or removed. An end date set by an admin is kept as the base. Saves nothing.
    public static async Task RefreshClosureDaysAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var today = SessionGenerator.TodayInBrussels();
        var subscriptions = db.Database.IsRelational()
            ? await db.Subscriptions
                .FromSqlInterpolated(
                    $"SELECT * FROM \"Subscriptions\" WHERE \"EndDate\" >= {today} ORDER BY \"Id\" FOR UPDATE")
                .ToListAsync(cancellationToken)
            : await db.Subscriptions.Where(s => s.EndDate >= today).ToListAsync(cancellationToken);
        var plans = await db.SubscriptionPlans.ToDictionaryAsync(p => p.Id, cancellationToken);
        var closures = await ClosureCalendar.LoadAsync(db, cancellationToken);

        foreach (var subscription in subscriptions)
        {
            // A one-off is only valid on the day of its session.
            if (subscription.HasCustomPeriod || plans[subscription.PlanId].ValidityDuration == 0
                || subscription.StartDate is not { } startDate
                || subscription.EndDate is not { } endDate)
            {
                continue;
            }

            var baseEnd = endDate.AddDays(-subscription.ClosureDays);
            subscription.EndDate = closures.Extend(
                PlanActivities(plans[subscription.PlanId]), startDate, baseEnd);
            subscription.ClosureDays = subscription.EndDate.Value.DayNumber - baseEnd.DayNumber;
        }
    }

    // The week given back to a started pack when a session is cancelled. It is added before the
    // closed days, so it stays when the closures change. Saves nothing.
    public static bool ExtendByOneWeek(Subscription subscription, ClosureCalendar closures, DateOnly today)
    {
        if (subscription.Plan.ValidityDuration == 0
            || subscription.StartDate is not { } startDate
            || startDate > today
            || subscription.EndDate is not { } endDate)
        {
            return false;
        }

        if (subscription.HasCustomPeriod)
        {
            subscription.EndDate = endDate.AddDays(7);
            return true;
        }

        var baseEnd = endDate.AddDays(7 - subscription.ClosureDays);
        subscription.EndDate = closures.Extend(PlanActivities(subscription.Plan), startDate, baseEnd);
        subscription.ClosureDays = subscription.EndDate.Value.DayNumber - baseEnd.DayNumber;
        return true;
    }

    private static bool IsUntouched(BookingCandidate candidate) =>
        candidate.Subscription.StartDate is null
        && candidate.Subscription.SessionsUsed == 0
        && candidate.ReservedDates.Count == 0;
}
