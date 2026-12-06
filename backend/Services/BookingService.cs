using System.Data;
using backend.Contracts.Reservations;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.Services;

public enum BookingFailure
{
    SessionNotFound,
    SessionCancelled,
    DeadlinePassed,
    AlreadyBooked,
    SessionFull,
    NoActiveSubscription,
    OutsideValidity,
    NoCredits,
    SingleSessionUnavailable,
    ConcurrentChange
}

public sealed record BookingResult(BookingResponse? Booking = null, BookingFailure? Failure = null);

public sealed class BookingService(AppDbContext db, SessionService sessionService)
{
    private const int MaxAttempts = 3;

    public Task<BookingResult> BookAsync(int clientId, int sessionId, CancellationToken cancellationToken) =>
        ReserveAsync(clientId, sessionId, isSingleSession: false, cancellationToken);

    // Matches the pack checkout: online payment is simulated and accepted by the server.
    public Task<BookingResult> BookSingleSessionAsync(
        int clientId, int sessionId, CancellationToken cancellationToken) =>
        ReserveAsync(clientId, sessionId, isSingleSession: true, cancellationToken);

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
        int clientId, int sessionId, bool isSingleSession, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await BookOnceAsync(clientId, sessionId, isSingleSession, cancellationToken);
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
        int clientId, int sessionId, bool isSingleSession, CancellationToken cancellationToken)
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

        if (!isSingleSession)
        {
            // A waiting pack may have to start before being used.
            await SubscriptionQueue.PromoteNextAsync(db, clientId, session.ActivityType, today, cancellationToken);
        }

        var (subscription, failure) = isSingleSession
            ? await CreateSingleSessionAsync(clientId, session.ActivityType, sessionDate, cancellationToken)
            : await LockSubscriptionForBookingAsync(
                clientId, session.ActivityType, today, sessionDate, cancellationToken);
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

        reservation.Subscription = subscription;
        reservation.Status = ReservationStatus.Confirmed;
        reservation.ReservedAt = now;
        subscription.SessionsUsed++;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(Booking: new BookingResponse(sessionId, session.MaxParticipants - occupied - 1,
            subscription.Plan.SessionCount - subscription.SessionsUsed));
    }

    private async Task<(Reservation? Reservation, int Occupied, BookingFailure? Failure)> CheckAvailabilityAsync(
        Session session, int clientId, CancellationToken cancellationToken)
    {
        if (session.Status != SessionStatus.Scheduled)
        {
            return (null, 0, BookingFailure.SessionCancelled);
        }

        if (session.StartsAt <= DateTime.UtcNow)
        {
            return (null, 0, BookingFailure.DeadlinePassed);
        }

        var reservation = await db.Reservations.FindAsync([clientId, session.Id], cancellationToken);
        if (reservation is not null && reservation.Status != ReservationStatus.Cancelled)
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

    private async Task<(Subscription? Subscription, BookingFailure? Failure)> LockSubscriptionForBookingAsync(
        int clientId, ActivityType activity, DateOnly today, DateOnly sessionDate,
        CancellationToken cancellationToken)
    {
        var candidates = await ActiveSubscriptions(db, clientId, today)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        while (true)
        {
            var (candidate, failure) = FindSubscription(candidates, activity, sessionDate);
            if (candidate is null)
            {
                return (null, failure);
            }

            var locked = await sessionService.LockSubscriptionAsync(candidate.Id, cancellationToken);
            await db.Entry(locked).Reference(s => s.Plan).LoadAsync(cancellationToken);
            if (locked.Status != SubscriptionStatus.Active || locked.StartDate is null
                || locked.EndDate is null || locked.StartDate > today || locked.EndDate < today)
            {
                candidates.Remove(candidate);
                continue;
            }

            candidates[candidates.IndexOf(candidate)] = locked;
            if (FindSubscription([locked], activity, sessionDate).Subscription is not null)
            {
                return (locked, null);
            }
        }
    }

    internal static IQueryable<Subscription> ActiveSubscriptions(
        AppDbContext db, int clientId, DateOnly day) =>
        db.Subscriptions.Include(s => s.Plan)
            .Where(s => s.ClientId == clientId && s.Status == SubscriptionStatus.Active
                && s.StartDate <= day && s.EndDate >= day)
            .OrderBy(s => s.EndDate)
            .ThenBy(s => s.Id);

    internal static (Subscription? Subscription, BookingFailure? Failure) FindSubscription(
        IEnumerable<Subscription> subscriptions, ActivityType activity, DateOnly date)
    {
        var matching = subscriptions.Where(s => s.Plan.ActivityType == activity).ToList();
        if (matching.Count == 0) return (null, BookingFailure.NoActiveSubscription);

        var valid = matching.Where(s => s.StartDate <= date && s.EndDate >= date).ToList();
        if (valid.Count == 0) return (null, BookingFailure.OutsideValidity);

        var subscription = valid.FirstOrDefault(s => s.SessionsUsed < s.Plan.SessionCount);
        return (subscription, subscription is null ? BookingFailure.NoCredits : null);
    }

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
