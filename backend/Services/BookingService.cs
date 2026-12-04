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
    ConcurrentChange
}

public sealed record BookingResult(BookingResponse? Booking = null, BookingFailure? Failure = null);

public sealed class BookingService(AppDbContext db)
{
    private const int MaxAttempts = 3;

    public async Task<BookingResult> BookAsync(
        int clientId, int sessionId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await BookOnceAsync(clientId, sessionId, cancellationToken);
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
        int clientId, int sessionId, CancellationToken cancellationToken)
    {
        // Capacity and credits are checked and committed against the same snapshot.
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var session = await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
        {
            return new(Failure: BookingFailure.SessionNotFound);
        }

        if (session.Status != SessionStatus.Scheduled)
        {
            return new(Failure: BookingFailure.SessionCancelled);
        }

        var now = DateTime.UtcNow;
        if (session.StartsAt <= now)
        {
            return new(Failure: BookingFailure.DeadlinePassed);
        }

        var reservation = await db.Reservations.FindAsync([clientId, sessionId], cancellationToken);
        if (reservation is not null && reservation.Status != ReservationStatus.Cancelled)
        {
            return new(Failure: BookingFailure.AlreadyBooked);
        }

        var occupied = await SessionService.OccupiedPlaces(db.Reservations)
            .CountAsync(r => r.SessionId == sessionId, cancellationToken);
        if (occupied >= session.MaxParticipants)
        {
            return new(Failure: BookingFailure.SessionFull);
        }

        var today = SessionGenerator.DateInBrussels(now);
        var sessionDate = SessionGenerator.DateInBrussels(session.StartsAt);
        var subscriptions = await ActiveSubscriptions(db, clientId, today)
            .ToListAsync(cancellationToken);
        var (subscription, failure) = FindSubscription(subscriptions, session.ActivityType, sessionDate);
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

        reservation.SubscriptionId = subscription.Id;
        reservation.Status = ReservationStatus.Confirmed;
        reservation.ReservedAt = now;
        subscription.SessionsUsed++;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(Booking: new BookingResponse(sessionId, session.MaxParticipants - occupied - 1,
            subscription.Plan.SessionCount - subscription.SessionsUsed));
    }

    internal static IQueryable<Subscription> ActiveSubscriptions(
        AppDbContext db, int clientId, DateOnly day) =>
        db.Subscriptions.Include(s => s.Plan)
            .Where(s => s.ClientId == clientId && s.Status == SubscriptionStatus.Active
                && s.StartDate <= day && s.EndDate >= day)
            .OrderBy(s => s.EndDate)
            .ThenBy(s => s.PurchasedAt)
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
