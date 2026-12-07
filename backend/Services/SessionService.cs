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
    private readonly TimeProvider _timeProvider;

    public SessionService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<CancelClientReservationResult> CancelClientReservationAsync(
        int clientId,
        int sessionId,
        bool confirmAfterDeadline,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var session = await LockSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.SessionNotFound);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (session.Status != SessionStatus.Scheduled || session.StartsAt <= now)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.SessionUnavailable);
        }

        var reservation = await _db.Reservations.SingleOrDefaultAsync(
            item => item.ClientId == clientId && item.SessionId == sessionId,
            cancellationToken);
        if (reservation is null)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.ReservationNotFound);
        }

        if (reservation.Status == ReservationStatus.Cancelled)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.AlreadyCancelled);
        }

        if (reservation.Status != ReservationStatus.Confirmed)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.SessionUnavailable);
        }

        var creditRestored = now < GetCancellationDeadlineUtc(session.StartsAt);
        if (!creditRestored && !confirmAfterDeadline)
        {
            return new CancelClientReservationResult(CancelClientReservationStatus.ConfirmationRequired);
        }

        if (creditRestored)
        {
            var subscription = await LockSubscriptionAsync(reservation.SubscriptionId, cancellationToken);
            subscription.SessionsUsed = Math.Max(0, subscription.SessionsUsed - 1);
        }

        reservation.Status = ReservationStatus.Cancelled;
        var sessionStart = GetSessionDateTime(session.StartsAt);
        var message = creditRestored
            ? $"Le client a annulé sa réservation pour la séance de {session.ActivityType} du {sessionStart:dd/MM/yyyy HH:mm}. Une séance lui a été restituée."
            : $"Le client a annulé hors délai sa réservation pour la séance de {session.ActivityType} du {sessionStart:dd/MM/yyyy HH:mm}. Aucun crédit n’a été restitué.";
        var administratorIds = await _db.Users
            .Where(user => user.Role == Role.Admin)
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);
        foreach (var administratorId in administratorIds)
        {
            AddCancellationNotification(administratorId, message);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new CancelClientReservationResult(CancelClientReservationStatus.Cancelled, creditRestored);
    }

    private static DateTime GetCancellationDeadlineUtc(DateTime sessionStartsAtUtc)
    {
        var localStart = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(sessionStartsAtUtc, DateTimeKind.Utc),
            SessionTimeZone);
        var localDeadline = localStart.TimeOfDay >= new TimeSpan(17, 0, 0)
            ? localStart.Date.AddHours(12)
            : localStart.Date.AddDays(-1).AddHours(20);

        return TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(localDeadline, DateTimeKind.Unspecified),
            SessionTimeZone);
    }

    public async Task<List<ScheduleSessionResponse>> GetSchedule(
        int? clientId = null, CancellationToken cancellationToken = default)
    {
        var occupied = OccupiedPlaces(_db.Reservations);
        var sessions = await _db.Sessions
            .OrderBy(s => s.StartsAt)
            .Select(s => new
            {
                s.Id,
                s.ActivityType,
                s.StartsAt,
                s.MaxParticipants,
                RemainingPlaces = Math.Max(0, s.MaxParticipants - occupied.Count(r => r.SessionId == s.Id)),
                s.Status,
                s.CancellationReason,
                IsBooked = clientId != null
                    && occupied.Any(r => r.ClientId == clientId && r.SessionId == s.Id)
            })
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;

        // A waiting pack may have to start before the schedule says what can be booked.
        if (clientId is int waitingClientId)
        {
            foreach (var activityType in Enum.GetValues<ActivityType>())
            {
                await SubscriptionQueue.PromoteNextAsync(
                    _db, waitingClientId, activityType, SessionGenerator.DateInBrussels(now), cancellationToken);
            }
        }

        var subscriptions = clientId is int id
            ? await BookingService.ActiveSubscriptions(_db, id, SessionGenerator.DateInBrussels(now))
                .AsNoTracking().ToListAsync(cancellationToken)
            : [];

        var singleSessionPrices = clientId is not null
            ? (await BookingService.SingleSessionPlans(_db)
                .Select(p => new { p.ActivityType, p.Price })
                .ToListAsync(cancellationToken))
                .GroupBy(p => p.ActivityType)
                .ToDictionary(group => group.Key, group => group.First().Price)
            : new Dictionary<ActivityType, decimal>();

        return sessions.Select(s =>
        {
            var canRequestBooking = clientId != null && !s.IsBooked
                && s.Status == SessionStatus.Scheduled && s.RemainingPlaces > 0;
            BookingFailure? reason = null;
            if (canRequestBooking)
            {
                reason = s.StartsAt <= now
                    ? BookingFailure.DeadlinePassed
                    : BookingService.FindSubscription(subscriptions, s.ActivityType,
                        SessionGenerator.DateInBrussels(s.StartsAt)).Failure;
            }

            decimal? price = canRequestBooking && s.StartsAt > now
                && singleSessionPrices.TryGetValue(s.ActivityType, out var singleSessionPrice)
                ? singleSessionPrice
                : null;
            return new ScheduleSessionResponse(s.Id, s.ActivityType.ToString(), s.StartsAt,
                s.MaxParticipants, s.RemainingPlaces, s.Status.ToString(), s.CancellationReason,
                s.IsBooked, reason?.ToString(), price);
        }).ToList();
    }

    public Task<List<CoachScheduleSessionResponse>> GetCoachScheduleAsync(
        int coachId,
        CancellationToken cancellationToken) =>
        _db.Sessions
            .AsNoTracking()
            .Where(session => session.CoachId == coachId)
            .OrderBy(session => session.StartsAt)
            .Select(session => new CoachScheduleSessionResponse(
                session.Id,
                session.ActivityType,
                session.StartsAt,
                session.Status,
                session.MaxParticipants,
                OccupiedPlaces(_db.Reservations)
                    .Count(reservation => reservation.SessionId == session.Id)))
            .ToListAsync(cancellationToken);

    internal static IQueryable<Reservation> OccupiedPlaces(IQueryable<Reservation> reservations) =>
        reservations.Where(r => r.Status != ReservationStatus.Cancelled);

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

        var session = await LockSessionAsync(sessionId, cancellationToken);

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

        // A waiting pack may have to start before being used.
        await SubscriptionQueue.PromoteNextAsync(
            _db, clientId, session.ActivityType, SessionGenerator.TodayInBrussels(), cancellationToken);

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
        NotificationCenter.Notify(
            _db,
            clientId,
            $"Vous avez été inscrit à la séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm}.");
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

    public async Task<CancelSessionResult> CancelSessionAsync(
        int sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        var normalizedReason = reason?.Trim();
        if (string.IsNullOrEmpty(normalizedReason) || normalizedReason.Length > 255)
        {
            return new CancelSessionResult(CancelSessionStatus.InvalidReason);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var session = await LockSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return new CancelSessionResult(CancelSessionStatus.SessionNotFound);
        }

        if (session.Status == SessionStatus.Cancelled)
        {
            return new CancelSessionResult(CancelSessionStatus.SessionAlreadyCancelled);
        }

        if (session.StartsAt <= DateTime.UtcNow)
        {
            return new CancelSessionResult(CancelSessionStatus.SessionStarted);
        }

        var notified = await CancelLoadedSessionAsync(session, normalizedReason, cancellationToken);

        await NotificationCenter.NotifyStaffAsync(
            _db,
            $"La séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm} a été annulée " +
            $"({notified} inscrit(s) prévenu(s)). Motif : {normalizedReason}",
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new CancelSessionResult(CancelSessionStatus.Cancelled);
    }

    /// <summary>
    /// Annule une séance déjà chargée (et verrouillée) dans la transaction en cours :
    /// rembourse et annule ses réservations, puis notifie les inscrits. N'enregistre rien.
    /// Renvoie le nombre d'inscrits notifiés.
    /// </summary>
    internal async Task<int> CancelLoadedSessionAsync(
        Session session,
        string reason,
        CancellationToken cancellationToken)
    {
        var reservations = await _db.Reservations
            .Where(reservation =>
                reservation.SessionId == session.Id &&
                reservation.Status != ReservationStatus.Cancelled)
            .OrderBy(reservation => reservation.SubscriptionId)
            .ThenBy(reservation => reservation.ClientId)
            .ToListAsync(cancellationToken);

        await RefundAndCancelReservationsAsync(reservations, cancellationToken);

        session.Status = SessionStatus.Cancelled;
        session.CancellationReason = reason;

        foreach (var reservation in reservations)
        {
            AddCancellationNotification(
                reservation.ClientId,
                $"Votre séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm} est annulée. " +
                $"Motif : {reason}");
        }

        return reservations.Count;
    }

    public async Task<RemoveClientFromSessionResult> RemoveClientFromSessionAsync(
        int sessionId,
        int clientId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var session = await LockSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return new RemoveClientFromSessionResult(RemoveClientFromSessionStatus.SessionNotFound);
        }

        if (session.Status == SessionStatus.Cancelled || session.StartsAt <= DateTime.UtcNow)
        {
            return new RemoveClientFromSessionResult(RemoveClientFromSessionStatus.SessionUnavailable);
        }

        var reservation = await _db.Reservations.SingleOrDefaultAsync(
            item => item.ClientId == clientId && item.SessionId == sessionId,
            cancellationToken);
        if (reservation is null)
        {
            return new RemoveClientFromSessionResult(RemoveClientFromSessionStatus.ReservationNotFound);
        }

        if (reservation.Status == ReservationStatus.Cancelled)
        {
            return new RemoveClientFromSessionResult(
                RemoveClientFromSessionStatus.ReservationAlreadyCancelled);
        }

        if (reservation.Status is ReservationStatus.Present or ReservationStatus.Absent)
        {
            return new RemoveClientFromSessionResult(
                RemoveClientFromSessionStatus.AttendanceAlreadyRecorded);
        }

        if (reservation.Status != ReservationStatus.Confirmed)
        {
            throw new InvalidOperationException($"Statut de réservation inattendu : {reservation.Status}.");
        }

        await RefundAndCancelReservationsAsync([reservation], cancellationToken);
        var sessionStart = GetSessionDateTime(session.StartsAt);
        AddCancellationNotification(
            reservation.ClientId,
            $"Votre inscription à la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm} " +
            "a été retirée par l’administrateur. Une séance a été restituée à votre abonnement.");

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RemoveClientFromSessionResult(RemoveClientFromSessionStatus.Removed);
    }

    internal async Task<Session?> LockSessionAsync(
        int sessionId,
        CancellationToken cancellationToken) =>
        _db.Database.IsRelational()
            ? await _db.Sessions
                .FromSqlInterpolated(
                    $"SELECT * FROM \"Sessions\" WHERE \"Id\" = {sessionId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
            : await _db.Sessions.SingleOrDefaultAsync(
                item => item.Id == sessionId,
                cancellationToken);

    internal async Task<Subscription> LockSubscriptionAsync(
        int subscriptionId,
        CancellationToken cancellationToken) =>
        _db.Database.IsRelational()
            ? await _db.Subscriptions
                .FromSqlInterpolated(
                    $"SELECT * FROM \"Subscriptions\" WHERE \"Id\" = {subscriptionId} FOR UPDATE")
                .SingleAsync(cancellationToken)
            : await _db.Subscriptions.SingleAsync(
                item => item.Id == subscriptionId,
                cancellationToken);

    private async Task RefundAndCancelReservationsAsync(
        IReadOnlyCollection<Reservation> reservations,
        CancellationToken cancellationToken)
    {
        foreach (var group in reservations
                     .GroupBy(reservation => reservation.SubscriptionId)
                     .OrderBy(group => group.Key))
        {
            var subscription = await LockSubscriptionAsync(group.Key, cancellationToken);
            subscription.SessionsUsed = Math.Max(0, subscription.SessionsUsed - group.Count());
        }

        foreach (var reservation in reservations)
        {
            reservation.Status = ReservationStatus.Cancelled;
        }
    }

    private void AddCancellationNotification(int recipientId, string message) =>
        _db.Notifications.Add(new Notification
        {
            RecipientId = recipientId,
            Message = message
        });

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
            var subscription = await LockSubscriptionAsync(subscriptionId, cancellationToken);
            await _db.Entry(subscription).Reference(item => item.Plan).LoadAsync(cancellationToken);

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

    private static DateTime GetSessionDateTime(DateTime startsAt)
    {
        var utcStartsAt = DateTime.SpecifyKind(startsAt, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utcStartsAt, SessionTimeZone);
    }

    private static DateOnly GetSessionDate(DateTime startsAt)
    {
        var utcStartsAt = DateTime.SpecifyKind(startsAt, DateTimeKind.Utc);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcStartsAt, SessionTimeZone));
    }

    public async Task<UpdateAttendanceStatus> UpdateAttendanceAsync(
        int sessionId,
        int clientId,
        AttendanceStatus status,
        CancellationToken cancellationToken)
    {
        var session = await _db.Sessions
            .SingleOrDefaultAsync(session => session.Id == sessionId, cancellationToken);

        if (session is null)
        {
            return UpdateAttendanceStatus.SessionNotFound;
        }

        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SessionTimeZone));
        if (GetSessionDate(session.StartsAt) > today)
        {
            return UpdateAttendanceStatus.FutureSession;
        }

        var reservationStatus = status switch
        {
            AttendanceStatus.Present => ReservationStatus.Present,
            AttendanceStatus.Absent => ReservationStatus.Absent,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid attendance status.")
        };

        var reservation = await _db.Reservations
            .SingleOrDefaultAsync(
                reservation =>
                    reservation.SessionId == sessionId &&
                    reservation.ClientId == clientId &&
                    reservation.Status != ReservationStatus.Cancelled,
                cancellationToken);

        if (reservation is null)
        {
            return UpdateAttendanceStatus.ReservationNotFound;
        }

        reservation.Status = reservationStatus;
        await _db.SaveChangesAsync(cancellationToken);
        return UpdateAttendanceStatus.Updated;
    }
}