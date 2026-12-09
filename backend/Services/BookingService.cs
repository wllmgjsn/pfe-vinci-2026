using System.Data;
using backend.Contracts.Reservations;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.Services;

public enum BookingFailure
{
    ClientNotFound,
    SessionNotFound,
    SessionCancelled,
    DeadlinePassed,
    TooFarAhead,
    AlreadyBooked,
    SessionFull,
    NoActiveSubscription,
    OutsideValidity,
    NoCredits,
    ConfirmationRequired,
    SubscriptionUnavailable,
    SingleSessionUnavailable,
    ConcurrentChange
}

public sealed record BookingResult(BookingResponse? Booking = null, BookingFailure? Failure = null);

public sealed class BookingService(AppDbContext db, SessionService sessionService)
{
    private const int MaxAttempts = 3;

    /// <summary>UC45: how many months ahead a client may book (session date, Brussels time).</summary>
    public const int MaxMonthsAhead = 3;

    /// <summary>
    /// First instant (UTC) out of the clients' reach: Brussels midnight on the day after
    /// today + <see cref="MaxMonthsAhead"/> months.
    /// </summary>
    public static DateTime BookingHorizonEndUtc() =>
        SessionGenerator.ToUtc(
            SessionGenerator.TodayInBrussels().AddMonths(MaxMonthsAhead).AddDays(1), TimeOnly.MinValue);

    /// <summary>
    /// True when the session falls after today + <see cref="MaxMonthsAhead"/> months (Brussels time).
    /// Applies to clients only, not to staff.
    /// </summary>
    public static bool IsTooFarAhead(DateTime startsAtUtc) => startsAtUtc >= BookingHorizonEndUtc();

    // subscriptionId: the one the client confirmed, when booking sets or moves its period.
    public Task<BookingResult> BookAsync(
        int clientId, int sessionId, int? subscriptionId, CancellationToken cancellationToken) =>
        ReserveAsync(clientId, sessionId, isSingleSession: false, subscriptionId, cancellationToken);

    // Matches the pack checkout: online payment is simulated and accepted by the server.
    public Task<BookingResult> BookSingleSessionAsync(
        int clientId, int sessionId, CancellationToken cancellationToken) =>
        ReserveAsync(clientId, sessionId, isSingleSession: true, subscriptionId: null, cancellationToken);

    // The subscriptions that can take this session, and why the others cannot.
    public async Task<(BookingOptionsResponse? Options, BookingFailure? Failure)> GetOptionsAsync(
        int clientId, int sessionId, CancellationToken cancellationToken)
    {
        var session = await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
        {
            return (null, BookingFailure.SessionNotFound);
        }

        var (_, _, failure) = await CheckAvailabilityAsync(session, clientId, cancellationToken);
        if (failure is not null)
        {
            return (null, failure);
        }

        var today = SessionGenerator.TodayInBrussels();
        var date = SessionGenerator.DateInBrussels(session.StartsAt);
        var candidates = await SubscriptionPeriod.LoadCandidatesAsync(db, clientId, today, cancellationToken);
        var closures = await ClosureCalendar.LoadAsync(db, cancellationToken);
        var choice = SubscriptionPeriod.Choose(candidates, session.ActivityType, date, today, closures);
        IEnumerable<SubscriptionFit> fits = choice.Covering is { } covering ? [covering] : choice.Moves;

        var options = fits.Select(fit => new BookingOption(
                fit.Candidate.Subscription.Id,
                fit.Candidate.Subscription.Plan.Name,
                fit.Candidate.Subscription.RemainingSessionsFor(session.ActivityType),
                fit.StartDate,
                fit.EndDate,
                fit.Candidate.Subscription.StartDate))
            .ToList();
        var unavailable = candidates
            .Where(c => c.Subscription.Plan.SupportsActivity(session.ActivityType)
                && c.Subscription.Plan.ValidityDuration > 0
                && SubscriptionPeriod.Fit(c, session.ActivityType, date, today, closures) is null)
            .OrderBy(c => c.Subscription.PurchasedAt)
            .Select(c => new UnavailableSubscription(
                c.Subscription.Id, c.Subscription.Plan.Name,
                Explain(c, session.ActivityType, today, closures)))
            .ToList();

        return (new BookingOptionsResponse(options, unavailable), null);
    }

    private static string Explain(
        BookingCandidate candidate, ActivityType activity, DateOnly today, ClosureCalendar closures)
    {
        var subscription = candidate.Subscription;
        if (subscription.RemainingSessionsFor(activity) <= 0)
        {
            return "Toutes ses séances sont déjà utilisées ou réservées.";
        }

        if (subscription.Plan.ValidityDuration > 0 && !(subscription.StartDate <= today)
            && candidate.ReservedDates.Count > 0)
        {
            var (from, until) = SubscriptionPeriod.BookableRange(
                subscription.Plan, candidate.ReservedDates, today, closures);
            return "Trop éloignée de vos réservations avec cet abonnement : " +
                $"il accepte les séances du {from:dd/MM/yyyy} au {until:dd/MM/yyyy}.";
        }

        return $"Valable du {subscription.StartDate:dd/MM/yyyy} au {subscription.EndDate:dd/MM/yyyy}.";
    }

    public async Task<(SingleSessionSummary? Summary, BookingFailure? Failure)> PreviewSingleSessionAsync(
        int clientId, int sessionId, CancellationToken cancellationToken)
    {
        var session = await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
        {
            return (null, BookingFailure.SessionNotFound);
        }

        var (_, _, failure) = await CheckAvailabilityAsync(session, clientId, cancellationToken);
        if (failure is not null)
        {
            return (null, failure);
        }

        var plan = await FindSingleSessionPlanAsync(session.ActivityType, cancellationToken);
        return plan is null
            ? (null, BookingFailure.SingleSessionUnavailable)
            : (new SingleSessionSummary(session.ActivityType, session.StartsAt, plan.Price), null);
    }

    private async Task<BookingResult> ReserveAsync(
        int clientId, int sessionId, bool isSingleSession, int? subscriptionId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await BookOnceAsync(clientId, sessionId, isSingleSession, subscriptionId, cancellationToken);
            }
            catch (Exception error) when (FindPostgresError(error) is
            {
                SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_Reservations"
            })
            {
                return new(Failure: BookingFailure.AlreadyBooked);
            }
            catch (Exception error) when (FindPostgresError(error)?.SqlState
                is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                if (attempt == MaxAttempts)
                {
                    return new(Failure: BookingFailure.ConcurrentChange);
                }

                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<BookingResult> BookOnceAsync(
        int clientId, int sessionId, bool isSingleSession, int? subscriptionId,
        CancellationToken cancellationToken)
    {
        // Match the staff endpoints: lock the session first, then the subscription to debit.
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);

        var session = await sessionService.LockSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return new(Failure: BookingFailure.SessionNotFound);
        }

        var (reservation, occupied, availabilityFailure) =
            await CheckAvailabilityAsync(session, clientId, cancellationToken);
        if (availabilityFailure is not null)
        {
            return new(Failure: availabilityFailure);
        }

        var now = DateTime.UtcNow;
        var today = SessionGenerator.DateInBrussels(now);
        var sessionDate = SessionGenerator.DateInBrussels(session.StartsAt);

        Subscription? subscription;
        SubscriptionFit? fit = null;
        BookingFailure? failure;
        if (isSingleSession)
        {
            (subscription, failure) = await CreateSingleSessionAsync(
                clientId, session.ActivityType, sessionDate, cancellationToken);
        }
        else
        {
            (subscription, fit, failure) = await sessionService.LockSubscriptionForBookingAsync(
                clientId, session.ActivityType, sessionDate, today,
                subscriptionId, allowDateChange: false, cancellationToken);
        }

        if (subscription is null)
        {
            return new(Failure: failure);
        }

        // Rechecking the clock also covers a booking that reached the cutoff during validation.
        now = DateTime.UtcNow;
        if (session.StartsAt <= now)
        {
            return new(Failure: BookingFailure.DeadlinePassed);
        }

        if (reservation is null)
        {
            reservation = new Reservation { ClientId = clientId, SessionId = sessionId };
            db.Reservations.Add(reservation);
        }

        if (isSingleSession)
        {
            db.Subscriptions.Add(subscription);
        }

        await JustificatifService.RemoveForReservationAsync(db, clientId, sessionId, cancellationToken);
        reservation.Subscription = subscription;
        reservation.Status = ReservationStatus.Confirmed;
        reservation.ReservedAt = now;
        if (fit is not null)
        {
            SubscriptionPeriod.Apply(subscription, fit, today);
        }

        subscription.UseSession(session.ActivityType);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(Booking: new BookingResponse(sessionId, session.MaxParticipants - occupied - 1,
            subscription.RemainingSessionsFor(session.ActivityType), subscription.Plan.Name));
    }

    private async Task<(Reservation? Reservation, int Occupied, BookingFailure? Failure)> CheckAvailabilityAsync(
        Session session, int clientId, CancellationToken cancellationToken)
    {
        if (await ClientAccountAccess.LockActiveClientAsync(db, clientId, cancellationToken) is null)
        {
            return (null, 0, BookingFailure.ClientNotFound);
        }

        if (session.Status != SessionStatus.Scheduled)
        {
            return (null, 0, BookingFailure.SessionCancelled);
        }

        if (session.StartsAt <= DateTime.UtcNow)
        {
            return (null, 0, BookingFailure.DeadlinePassed);
        }

        if (IsTooFarAhead(session.StartsAt))
        {
            return (null, 0, BookingFailure.TooFarAhead);
        }

        var reservation = await db.Reservations.FindAsync([clientId, session.Id], cancellationToken);
        if (reservation is not null && reservation.Status is not (ReservationStatus.Cancelled or ReservationStatus.LateCancelled))
        {
            return (null, 0, BookingFailure.AlreadyBooked);
        }

        var occupied = await SessionService.OccupiedPlaces(db.Reservations)
            .CountAsync(r => r.SessionId == session.Id, cancellationToken);
        return occupied >= session.MaxParticipants
            ? (null, occupied, BookingFailure.SessionFull)
            : (reservation, occupied, null);
    }

    private async Task<(Subscription? Subscription, BookingFailure? Failure)> CreateSingleSessionAsync(
        int clientId, ActivityType activity, DateOnly sessionDate, CancellationToken cancellationToken)
    {
        var plan = await FindSingleSessionPlanAsync(activity, cancellationToken);
        if (plan is null)
        {
            return (null, BookingFailure.SingleSessionUnavailable);
        }

        return (new Subscription
        {
            ClientId = clientId,
            Plan = plan,
            PricePaid = plan.Price,
            StartDate = sessionDate,
            EndDate = sessionDate,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        }, null);
    }

    private Task<SubscriptionPlan?> FindSingleSessionPlanAsync(
        ActivityType activity, CancellationToken cancellationToken) =>
        SingleSessionPlans(db).FirstOrDefaultAsync(p => p.ActivityType == activity, cancellationToken);

    internal static IQueryable<SubscriptionPlan> SingleSessionPlans(AppDbContext db) =>
        db.SubscriptionPlans
            .Where(p => p.IsActive && p.SessionCount == 1 && p.ValidityDuration == 0)
            .OrderByDescending(p => p.Id);

    private static PostgresException? FindPostgresError(Exception? error)
    {
        while (error is not null)
        {
            if (error is PostgresException postgres)
            {
                return postgres;
            }

            error = error.InnerException;
        }

        return null;
    }
}
