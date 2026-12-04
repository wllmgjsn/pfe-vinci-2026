using backend.Data;
using backend.Models;
using backend.Contracts.ScheduledSessions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;

namespace backend.Services;

public class SessionService
{
    private static readonly TimeZoneInfo SessionTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    private readonly AppDbContext _db;
    public SessionService(AppDbContext db) { _db = db; }

    public async Task<List<ScheduleSessionResponse>> GetSchedule()
    => await (
        from s in _db.Sessions
        let reservedPlaces = s.Reservations.Count(r => r.Status != ReservationStatus.Cancelled)
        let remainingPlaces = s.MaxParticipants - reservedPlaces
        select new ScheduleSessionResponse(
            s.Id,
            s.ActivityType.ToString(),
            s.StartsAt,
            s.MaxParticipants,
            remainingPlaces > 0 ? remainingPlaces : 0,
            s.Status.ToString(),
            s.CancellationReason))
        .ToListAsync();

    public async Task<List<SessionParticipantResponse>?> GetParticipantsAsync(
        int sessionId,
        CancellationToken cancellationToken)
    {
        var sessionExists = await _db.Sessions
            .AnyAsync(session => session.Id == sessionId, cancellationToken);

        if (!sessionExists)
        {
            return null;
        }

        return await _db.Reservations
            .AsNoTracking()
            .Where(reservation =>
                reservation.SessionId == sessionId &&
                reservation.Status != ReservationStatus.Cancelled)
            .OrderBy(reservation => reservation.Client.LastName)
            .ThenBy(reservation => reservation.Client.FirstName)
            .Select(reservation => new SessionParticipantResponse(
                reservation.ClientId,
                reservation.Client.FirstName,
                reservation.Client.LastName,
                reservation.Status.ToString(),
                reservation.Subscription.Plan.Name,
                reservation.Subscription.Status.ToString()))
            .ToListAsync(cancellationToken);
    }

    public async Task<AddClientToSessionResult> AddClientToSessionAsync(
        int sessionId,
        int clientId,
        bool confirmOverride,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var session = _db.Database.IsRelational()
            ? await _db.Sessions
                .FromSqlInterpolated(
                    $"SELECT * FROM \"Sessions\" WHERE \"Id\" = {sessionId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
            : await _db.Sessions.SingleOrDefaultAsync(
                item => item.Id == sessionId,
                cancellationToken);

        if (session is null)
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.SessionNotFound);
        }

        var client = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                user => user.Id == clientId && user.Role == Role.Client,
                cancellationToken);

        if (client is null)
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.ClientNotFound);
        }

        if (session.Status == SessionStatus.Cancelled || session.StartsAt <= DateTime.UtcNow)
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.SessionUnavailable);
        }

        var reservation = await _db.Reservations.SingleOrDefaultAsync(
            item => item.ClientId == clientId && item.SessionId == sessionId,
            cancellationToken);

        if (reservation is not null && reservation.Status != ReservationStatus.Cancelled)
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.AlreadyReserved);
        }

        var sessionDate = GetSessionDate(session.StartsAt);
        var eligibleSubscription = await LockEligibleSubscriptionAsync(
            clientId,
            session.ActivityType,
            sessionDate,
            cancellationToken);
        var isFull = await _db.Reservations.CountAsync(
            item => item.SessionId == sessionId && item.Status != ReservationStatus.Cancelled,
            cancellationToken) >= session.MaxParticipants;
        var warnings = new List<string>();

        if (isFull)
        {
            warnings.Add("La séance est complète. R12 permet de confirmer malgré cette capacité.");
        }

        if (eligibleSubscription is null)
        {
            warnings.Add(
                "Aucun abonnement valide pour cette séance n’est disponible. " +
                "Une réservation ne peut pas être enregistrée sans abonnement associé.");
        }

        if (warnings.Count > 0 && !confirmOverride)
        {
            return new AddClientToSessionResult(
                AddClientToSessionStatus.ConfirmationRequired,
                warnings.ToArray());
        }

        if (eligibleSubscription is null)
        {
            return new AddClientToSessionResult(
                AddClientToSessionStatus.SubscriptionRequired,
                warnings.ToArray());
        }

        if (reservation is null)
        {
            reservation = new Reservation
            {
                ClientId = clientId,
                SessionId = sessionId,
                SubscriptionId = eligibleSubscription.Id,
                Status = ReservationStatus.Confirmed,
                ReservedAt = DateTime.UtcNow
            };
            _db.Reservations.Add(reservation);
        }
        else
        {
            reservation.SubscriptionId = eligibleSubscription.Id;
            reservation.Status = ReservationStatus.Confirmed;
            reservation.ReservedAt = DateTime.UtcNow;
        }

        eligibleSubscription.SessionsUsed++;
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "PK_Reservations"
        })
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.AlreadyReserved);
        }

        return new AddClientToSessionResult(
            AddClientToSessionStatus.Added,
            Participant: new SessionParticipantResponse(
                client.Id,
                client.FirstName,
                client.LastName,
                reservation.Status.ToString(),
                eligibleSubscription.Plan.Name,
                eligibleSubscription.Status.ToString()));
    }

    private async Task<Subscription?> LockEligibleSubscriptionAsync(
        int clientId,
        ActivityType activityType,
        DateOnly sessionDate,
        CancellationToken cancellationToken)
    {
        var candidateIds = await _db.Subscriptions
            .Where(subscription =>
                subscription.ClientId == clientId &&
                subscription.Status == SubscriptionStatus.Active &&
                subscription.Plan.ActivityType == activityType &&
                subscription.StartDate != null &&
                subscription.EndDate != null &&
                subscription.StartDate <= sessionDate &&
                subscription.EndDate >= sessionDate &&
                subscription.SessionsUsed < subscription.Plan.SessionCount)
            .OrderBy(subscription => subscription.EndDate)
            .ThenBy(subscription => subscription.Id)
            .Select(subscription => subscription.Id)
            .ToListAsync(cancellationToken);

        foreach (var subscriptionId in candidateIds)
        {
            var subscription = _db.Database.IsRelational()
                ? await _db.Subscriptions
                    .FromSqlInterpolated(
                        $"SELECT * FROM \"Subscriptions\" WHERE \"Id\" = {subscriptionId} FOR UPDATE")
                    .Include(item => item.Plan)
                    .SingleAsync(cancellationToken)
                : await _db.Subscriptions
                    .Include(item => item.Plan)
                    .SingleAsync(item => item.Id == subscriptionId, cancellationToken);

            if (IsEligible(subscription, activityType, sessionDate))
            {
                return subscription;
            }
        }

        return null;
    }

    private static bool IsEligible(
        Subscription subscription,
        ActivityType activityType,
        DateOnly sessionDate) =>
        subscription.Status == SubscriptionStatus.Active &&
        subscription.Plan.ActivityType == activityType &&
        subscription.StartDate is not null &&
        subscription.EndDate is not null &&
        subscription.StartDate <= sessionDate &&
        subscription.EndDate >= sessionDate &&
        (subscription.Plan.ValidityDuration != 0 ||
            (subscription.StartDate == sessionDate && subscription.EndDate == sessionDate)) &&
        subscription.SessionsUsed < subscription.Plan.SessionCount;

    private static DateOnly GetSessionDate(DateTime startsAt)
    {
        var utcStartsAt = DateTime.SpecifyKind(startsAt, DateTimeKind.Utc);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcStartsAt, SessionTimeZone));
    }
}