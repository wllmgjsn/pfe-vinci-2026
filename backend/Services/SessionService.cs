using backend.Data;
using backend.Models;
using backend.Contracts.ScheduledSessions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;
using System.Net;

namespace backend.Services;

public class SessionService
{
    private static readonly TimeZoneInfo SessionTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    // A session starting at this local time or later is an evening session.
    private static readonly TimeOnly EveningStart = new(17, 0);

    // UC50: evening sessions are checked the same day, the others the evening before.
    public static readonly TimeOnly EveningSessionsCheckTime = new(13, 0);
    public static readonly TimeOnly MorningSessionsCheckTime = new(20, 0);

    private const string UnderbookedReason = "Nombre d’inscrits insuffisant (6 ou moins).";

    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly IEmailSender? _emailSender;
    private readonly ILogger<SessionService>? _logger;

    // emails are only sent once the cancellation is committed.
    private readonly List<EmailMessage> _pendingEmails = [];

    public SessionService(
        AppDbContext db,
        TimeProvider? timeProvider = null,
        IEmailSender? emailSender = null,
        ILogger<SessionService>? logger = null)
    {
        _db = db;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _emailSender = emailSender;
        _logger = logger;
    }

    public async Task<CancelClientReservationResult> CancelClientReservationAsync(
        int clientId,
        int sessionId,
        bool confirmAfterDeadline,
        CancellationToken cancellationToken,
        CancellationJustification? justification = null)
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

        if (reservation.Status is ReservationStatus.Cancelled or ReservationStatus.LateCancelled)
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

        // A late cancellation keeps the credit until the staff decides on the justification.
        reservation.Status = creditRestored ? ReservationStatus.Cancelled : ReservationStatus.LateCancelled;
        var hasJustification = !creditRestored && justification is not null;
        if (!creditRestored)
        {
            // The one-off was used up by a late cancellation: it cannot be booked again.
            var used = await LockSubscriptionAsync(reservation.SubscriptionId, cancellationToken);
            await _db.Entry(used).Reference(s => s.Plan).LoadAsync(cancellationToken);
            if (used.Plan.ValidityDuration == 0)
            {
                used.Status = SubscriptionStatus.Expired;
            }
        }

        if (hasJustification)
        {
            _db.Justificatifs.Add(new Justificatif
            {
                ClientId = clientId,
                SessionId = sessionId,
                Comment = justification!.Comment,
                Proof = justification.Proof,
                ProofContentType = justification.ProofContentType,
                SubmittedAt = now
            });
        }

        if (creditRestored)
        {
            var subscription = await LockSubscriptionAsync(reservation.SubscriptionId, cancellationToken);
            await _db.Entry(subscription).Reference(s => s.Plan).LoadAsync(cancellationToken);
            subscription.RestoreSession(session.ActivityType);
            await SubscriptionPeriod.RecomputeAfterCancellationAsync(_db, subscription, cancellationToken);
        }

        var sessionStart = GetSessionDateTime(session.StartsAt);
        var clientName = await _db.Users
            .Where(user => user.Id == clientId)
            .Select(user => user.FirstName + " " + user.LastName)
            .SingleAsync(cancellationToken);
        var message = creditRestored
            ? $"{clientName} a annulé sa réservation pour la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm}. Une séance lui a été restituée."
            : $"{clientName} a annulé hors délai sa réservation pour la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm}. Aucun crédit n’a été restitué.";
        if (creditRestored)
        {
            await NotificationCenter.NotifyStaffAsync(_db, message, cancellationToken);
        }
        else
        {
            // A late cancellation and its justification concern admins only: students are not notified.
            await NotificationCenter.NotifyAdminsAsync(
                _db,
                hasJustification ? message + " Un justificatif est en attente de validation." : message,
                cancellationToken);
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
        var localDeadline = localStart.TimeOfDay >= EveningStart.ToTimeSpan()
            ? localStart.Date.AddHours(12)
            : localStart.Date.AddDays(-1).AddHours(20);

        return TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(localDeadline, DateTimeKind.Unspecified),
            SessionTimeZone);
    }

    // Clients and visitors only see the sessions they can book (UC45); staff see them all.
    public async Task<List<ScheduleSessionResponse>> GetSchedule(
        int? clientId = null, bool limitToBookingHorizon = true, CancellationToken cancellationToken = default)
    {
        var occupied = OccupiedPlaces(_db.Reservations);
        var visible = _db.Sessions.AsQueryable();
        if (limitToBookingHorizon)
        {
            var horizonEnd = BookingService.BookingHorizonEndUtc();
            visible = visible.Where(s => s.StartsAt < horizonEnd);
        }

        var sessions = await visible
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
        var today = SessionGenerator.DateInBrussels(now);

        var candidates = clientId is int id
            ? await SubscriptionPeriod.LoadCandidatesAsync(_db, id, today, cancellationToken)
            : [];
        var closures = await ClosureCalendar.LoadAsync(_db, cancellationToken);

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
            var needsChoice = false;
            string? warning = null;
            int? oneOffId = null;
            var oneOffCount = 0;
            if (canRequestBooking)
            {
                if (s.StartsAt <= now)
                {
                    reason = BookingFailure.DeadlinePassed;
                }
                else
                {
                    var choice = SubscriptionPeriod.Choose(
                        candidates, s.ActivityType, SessionGenerator.DateInBrussels(s.StartsAt), today, closures);
                    reason = choice.Failure;
                    needsChoice = choice.Covering is null && choice.Moves.Count > 0;
                    warning = RunningOutWarning(choice.Covering, s.ActivityType, today);
                    var oneOffs = SubscriptionPeriod.UnusedOneOffs(candidates, s.ActivityType).ToList();
                    oneOffId = oneOffs.FirstOrDefault()?.Subscription.Id;
                    oneOffCount = oneOffs.Count;
                }
            }

            decimal? price = canRequestBooking && s.StartsAt > now
                && singleSessionPrices.TryGetValue(s.ActivityType, out var singleSessionPrice)
                ? singleSessionPrice
                : null;
            return new ScheduleSessionResponse(s.Id, s.ActivityType.ToString(), s.StartsAt,
                s.MaxParticipants, s.RemainingPlaces, s.Status.ToString(), s.CancellationReason,
                s.IsBooked, reason?.ToString(), price, needsChoice, warning, oneOffId, oneOffCount);
        }).ToList();
    }

    // Tells the client that the pack about to be used is nearly finished.
    private static string? RunningOutWarning(
        SubscriptionFit? fit, ActivityType activity, DateOnly today)
    {
        if (fit is null)
        {
            return null;
        }

        var subscription = fit.Candidate.Subscription;
        var remaining = subscription.RemainingSessionsFor(activity);
        if (remaining <= 2)
        {
            return $"Plus que {remaining} séance{(remaining > 1 ? "s" : "")} sur votre abonnement.";
        }

        return fit.StartDate <= today && fit.EndDate <= today.AddDays(7)
            ? $"Votre abonnement se termine le {fit.EndDate:dd/MM/yyyy}."
            : null;
    }

    internal static IQueryable<Reservation> OccupiedPlaces(IQueryable<Reservation> reservations) =>
        reservations.Where(r => r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.LateCancelled);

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

        var participants = await _db.Reservations
            .AsNoTracking()
            .Where(reservation =>
                reservation.SessionId == sessionId &&
                reservation.Status != ReservationStatus.Cancelled &&
                reservation.Status != ReservationStatus.LateCancelled)
            .OrderBy(reservation => reservation.Client.LastName)
            .ThenBy(reservation => reservation.Client.FirstName)
            .Select(reservation => new
            {
                reservation.ClientId,
                reservation.Client.FirstName,
                reservation.Client.LastName,
                reservation.Status,
                PlanName = reservation.Subscription.Plan.Name,
                reservation.Subscription.Plan.ValidityDuration,
                SubscriptionStatus = reservation.Subscription.Status,
                reservation.Subscription.StartDate
            })
            .ToListAsync(cancellationToken);

        var today = SessionGenerator.TodayInBrussels();
        return participants.Select(p => new SessionParticipantResponse(
                p.ClientId,
                p.FirstName,
                p.LastName,
                p.Status.ToString(),
                p.PlanName,
                SubscriptionPeriod.StatusOn(p.SubscriptionStatus, p.ValidityDuration, p.StartDate, today)
                    .ToString()))
            .ToList();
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

        var client = await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken);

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

        if (reservation is not null && reservation.Status is not (ReservationStatus.Cancelled or ReservationStatus.LateCancelled))
        {
            return new AddClientToSessionResult(AddClientToSessionStatus.AlreadyReserved);
        }

        var sessionDate = GetSessionDate(session.StartsAt);

        var today = SessionGenerator.TodayInBrussels();
        // Staff do not pick: a covering pack first, then an unused one-off, then the oldest pack that fits.
        var (eligibleSubscription, fit, _) = await LockSubscriptionForBookingAsync(
            clientId, session.ActivityType, sessionDate, today,
            requestedId: null, allowDateChange: true, cancellationToken);
        var isFull = await _db.Reservations.CountAsync(
            item => item.SessionId == sessionId && item.Status != ReservationStatus.Cancelled && item.Status != ReservationStatus.LateCancelled,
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
            await JustificatifService.RemoveForReservationAsync(_db, clientId, sessionId, cancellationToken);
            reservation.SubscriptionId = eligibleSubscription.Id;
            reservation.Status = ReservationStatus.Confirmed;
            reservation.ReservedAt = DateTime.UtcNow;
        }

        SubscriptionPeriod.Apply(eligibleSubscription, fit!, today);
        eligibleSubscription.UseSession(session.ActivityType);
        await NotificationCenter.NotifyClientAsync(
            _db, clientId,
            $"Vous avez été inscrit à la séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm}.",
            cancellationToken);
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
                SubscriptionPeriod.StatusOn(eligibleSubscription.Status,
                    eligibleSubscription.Plan.ValidityDuration, eligibleSubscription.StartDate, today).ToString()));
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

        var notified = await CancelLoadedSessionAsync(
            session, normalizedReason, cancellationToken, extendSubscriptions: true);

        await NotifyStaffOfCancellationAsync(session, notified, normalizedReason, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await SendPendingEmailsAsync();

        return new CancelSessionResult(CancelSessionStatus.Cancelled);
    }

    /// <summary>
    /// UC50: sessions to check at this deadline in Brussels time. At 13:00, check that evening's sessions.
    /// At 20:00, check the following day's sessions that start before 17:00.
    /// </summary>
    public async Task<List<int>> GetSessionsToCheckAsync(
        DateTime localCheckTime,
        CancellationToken cancellationToken)
    {
        var checkDate = DateOnly.FromDateTime(localCheckTime);
        var checkTime = TimeOnly.FromDateTime(localCheckTime);
        DateTime fromUtc, toUtc;
        if (checkTime == EveningSessionsCheckTime)
        {
            fromUtc = SessionGenerator.ToUtc(checkDate, EveningStart);
            toUtc = SessionGenerator.ToUtc(checkDate.AddDays(1), TimeOnly.MinValue);
        }
        else if (checkTime == MorningSessionsCheckTime)
        {
            fromUtc = SessionGenerator.ToUtc(checkDate.AddDays(1), TimeOnly.MinValue);
            toUtc = SessionGenerator.ToUtc(checkDate.AddDays(1), EveningStart);
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(localCheckTime), localCheckTime, "Not a check time.");
        }

        return await _db.Sessions
            .Where(s => s.Status == SessionStatus.Scheduled && s.StartsAt >= fromUtc && s.StartsAt < toUtc)
            .OrderBy(s => s.StartsAt)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// UC50: Cancels a session with too few participants, restores their credits,
    /// extends their subscriptions, and notifies them. Returns true if the session was cancelled.
    /// </summary>
    public async Task<bool> CancelIfUnderbookedAsync(int sessionId, CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var session = await LockSessionAsync(sessionId, cancellationToken);
        if (session is null
            || session.Status != SessionStatus.Scheduled
            || session.StartsAt <= _timeProvider.GetUtcNow().UtcDateTime)
        {
            return false;
        }

        var registered = await OccupiedPlaces(_db.Reservations)
            .CountAsync(r => r.SessionId == sessionId, cancellationToken);
        if (registered > Session.MaxParticipantsForAutoCancellation)
        {
            return false;
        }

        var notified = await CancelLoadedSessionAsync(
            session, UnderbookedReason, cancellationToken, extendSubscriptions: true);
        await NotifyStaffOfCancellationAsync(session, notified, UnderbookedReason, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await SendPendingEmailsAsync();
        return true;
    }

    private Task NotifyStaffOfCancellationAsync(
        Session session,
        int notified,
        string reason,
        CancellationToken cancellationToken) =>
        NotificationCenter.NotifyStaffAsync(
            _db,
            $"La séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm} a été annulée " +
            $"({notified} inscrit(s) concerné(s)). Motif : {reason}",
            cancellationToken);

    /// <summary>
    /// Cancels a session already loaded and locked in the current transaction.
    /// Restores credits, cancels reservations, and notifies participants. Leaves saving to the caller.
    /// With <paramref name="extendSubscriptions"/>, it also extends participants' started subscriptions
    /// by one week. Centre or activity closures already account for their closed days.
    /// Returns the number of participants notified.
    /// </summary>
    internal async Task<int> CancelLoadedSessionAsync(
        Session session,
        string reason,
        CancellationToken cancellationToken,
        bool extendSubscriptions = false)
    {
        var reservations = await _db.Reservations
            .Where(reservation =>
                reservation.SessionId == session.Id &&
                reservation.Status != ReservationStatus.Cancelled &&
                reservation.Status != ReservationStatus.LateCancelled)
            .OrderBy(reservation => reservation.SubscriptionId)
            .ThenBy(reservation => reservation.ClientId)
            .ToListAsync(cancellationToken);

        var refunded = await RefundAndCancelReservationsAsync(
            reservations, session.ActivityType, centreCancellation: true, cancellationToken);

        session.Status = SessionStatus.Cancelled;
        session.CancellationReason = reason;

        var clients = await LoadClientsAsync(reservations, cancellationToken);
        var sessionStart = GetSessionDateTime(session.StartsAt);
        var closures = extendSubscriptions
            ? await ClosureCalendar.LoadAsync(_db, cancellationToken)
            : null;
        var today = SessionGenerator.TodayInBrussels();
        foreach (var reservation in reservations)
        {
            var message =
                $"Votre séance de {session.ActivityType} du {GetSessionDateTime(session.StartsAt):dd'/'MM'/'yyyy HH:mm} est annulée. " +
                (refunded.Contains(reservation.SubscriptionId) ? "Vous serez bientôt remboursé(e). " : "") +
                $"Motif : {reason}";
            if (closures is not null && !refunded.Contains(reservation.SubscriptionId))
            {
                // Already locked, with its plan loaded, by the refund above.
                var subscription = (await _db.Subscriptions.FindAsync(
                    [reservation.SubscriptionId], cancellationToken))!;
                if (SubscriptionPeriod.ExtendByOneWeek(subscription, closures, today))
                {
                    message += $" Votre abonnement est prolongé d’une semaine, jusqu’au {subscription.EndDate:dd'/'MM'/'yyyy}.";
                }
            }

            NotificationCenter.Notify(_db, reservation.ClientId, message);
            await InformClientAsync(
                clients[reservation.ClientId],
                $"Séance annulée : {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm}",
                message,
                $"sa séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm} est annulée. Motif : {reason}",
                cancellationToken);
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

        if (reservation.Status is ReservationStatus.Cancelled or ReservationStatus.LateCancelled)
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

        await RefundAndCancelReservationsAsync(
            [reservation], session.ActivityType, centreCancellation: false, cancellationToken);
        var sessionStart = GetSessionDateTime(session.StartsAt);
        var message =
            $"Votre inscription à la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm} " +
            "a été retirée par l’administrateur. Une séance a été restituée à votre abonnement.";
        NotificationCenter.Notify(_db, reservation.ClientId, message);
        var clients = await LoadClientsAsync([reservation], cancellationToken);
        await InformClientAsync(
            clients[reservation.ClientId],
            $"Inscription retirée : {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm}",
            message,
            $"son inscription à la séance de {session.ActivityType} du {sessionStart:dd'/'MM'/'yyyy HH:mm} " +
            "a été retirée par l’administrateur (séance restituée à son abonnement).",
            cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await SendPendingEmailsAsync();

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

    // Annule les réservations. Si le centre annule, une séance unique n'est pas recréditée :
    // l'abonnement passe à Refunded. Sinon (ou pour un pack), le crédit est rendu.
    // Renvoie les identifiants des abonnements remboursés.
    private async Task<HashSet<int>> RefundAndCancelReservationsAsync(
        IReadOnlyCollection<Reservation> reservations,
        ActivityType activity,
        bool centreCancellation,
        CancellationToken cancellationToken)
    {
        var subscriptions = new List<Subscription>();
        var refunded = new HashSet<int>();
        foreach (var group in reservations
                     .GroupBy(reservation => reservation.SubscriptionId)
                     .OrderBy(group => group.Key))
        {
            var subscription = await LockSubscriptionAsync(group.Key, cancellationToken);
            await _db.Entry(subscription).Reference(s => s.Plan).LoadAsync(cancellationToken);

            if (centreCancellation && subscription.Plan.ValidityDuration == 0)
            {
                subscription.Status = SubscriptionStatus.Refunded;
                refunded.Add(subscription.Id);
                continue;
            }

            for (var index = 0; index < group.Count(); index++)
            {
                subscription.RestoreSession(activity);
            }
            subscriptions.Add(subscription);
        }

        foreach (var reservation in reservations)
        {
            reservation.Status = ReservationStatus.Cancelled;
        }

        foreach (var subscription in subscriptions)
        {
            await SubscriptionPeriod.RecomputeAfterCancellationAsync(_db, subscription, cancellationToken);
        }

        return refunded;
    }

    private Task<Dictionary<int, User>> LoadClientsAsync(
        IReadOnlyCollection<Reservation> reservations,
        CancellationToken cancellationToken)
    {
        var clientIds = reservations.Select(reservation => reservation.ClientId).Distinct().ToList();
        return _db.Users
            .Where(user => clientIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, cancellationToken);
    }

    /// <summary>
    /// UC51 : un client avec une adresse e-mail reçoit un mail (envoyé après le commit) ;
    /// un client sans e-mail ne peut pas être prévenu autrement que par téléphone,
    /// les students reçoivent donc une notification pour l'appeler.
    /// </summary>
    private async Task InformClientAsync(
        User client,
        string subject,
        string message,
        string reasonToCall,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(client.Email))
        {
            _pendingEmails.Add(BuildCancellationEmail(client, subject, message));
            return;
        }

        var phone = string.IsNullOrWhiteSpace(client.PhoneNumber) ? "pas de numéro" : client.PhoneNumber;
        var callMessage = $"À appeler : {client.FirstName} {client.LastName} ({phone}), {reasonToCall}";
        if (callMessage.Length > NotificationMaxLength)
        {
            callMessage = callMessage[..(NotificationMaxLength - 1)] + "…";
        }

        await NotificationCenter.NotifyStudentsAsync(_db, callMessage, cancellationToken);
    }

    private const int NotificationMaxLength = 500;

    private static EmailMessage BuildCancellationEmail(User client, string subject, string message)
    {
        var greeting = $"Bonjour {client.FirstName},";
        const string closing = "Vous pouvez réserver une autre séance depuis votre espace Kineline ou en contactant le centre.";
        const string signature = "L’équipe Kineline";
        return new EmailMessage(
            client.Email!,
            subject,
            $"{greeting}\n\n{message}\n\n{closing}\n\n{signature}",
            $"<p>{WebUtility.HtmlEncode(greeting)}</p>"
                + $"<p>{WebUtility.HtmlEncode(message)}</p>"
                + $"<p>{WebUtility.HtmlEncode(closing)}</p>"
                + $"<p>{WebUtility.HtmlEncode(signature)}</p>");
    }

    /// <summary>
    /// UC51 : envoie les e-mails préparés par les annulations, à appeler après le commit.
    /// Un échec d'envoi est journalisé sans annuler l'annulation déjà enregistrée.
    /// </summary>
    public async Task SendPendingEmailsAsync()
    {
        var emails = _pendingEmails.ToList();
        _pendingEmails.Clear();
        if (_emailSender is null)
        {
            return;
        }

        foreach (var email in emails)
        {
            try
            {
                // Not the request token: the cancellation is already committed.
                await _emailSender.SendAsync(email, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger?.LogError(exception, "Could not send the cancellation email to {Recipient}.", email.Recipient);
            }
        }
    }

    // Locks the subscription to debit. Without a requested one, a covering pack is taken;
    // a one-off or a pack whose dates would change is only taken when allowed.
    internal async Task<(Subscription? Subscription, SubscriptionFit? Fit, BookingFailure? Failure)>
        LockSubscriptionForBookingAsync(
            int clientId,
            ActivityType activity,
            DateOnly sessionDate,
            DateOnly today,
            int? requestedId,
            bool allowDateChange,
            CancellationToken cancellationToken)
    {
        var candidates = await SubscriptionPeriod.LoadCandidatesAsync(_db, clientId, today, cancellationToken);
        var closures = await ClosureCalendar.LoadAsync(_db, cancellationToken);

        while (true)
        {
            var choice = SubscriptionPeriod.Choose(candidates, activity, sessionDate, today, closures);
            var id = requestedId
                ?? choice.Covering?.Candidate.Subscription.Id
                ?? (allowDateChange
                    ? SubscriptionPeriod.UnusedOneOffs(candidates, activity).FirstOrDefault()?.Subscription.Id
                        ?? choice.Moves.FirstOrDefault()?.Candidate.Subscription.Id
                    : null);
            if (id is null)
            {
                return (null, null,
                    choice.Moves.Count > 0 ? BookingFailure.ConfirmationRequired : choice.Failure);
            }

            var candidate = candidates.SingleOrDefault(
                c => c.Subscription.Id == id && c.Subscription.Plan.SupportsActivity(activity));
            if (candidate is null)
            {
                return (null, null, BookingFailure.SubscriptionUnavailable);
            }

            // Read again under the lock: another booking may have used or moved it.
            var locked = await LockSubscriptionAsync(candidate.Subscription.Id, cancellationToken);
            await _db.Entry(locked).Reference(item => item.Plan).LoadAsync(cancellationToken);
            var dates = await SubscriptionPeriod.LoadReservedDatesAsync(_db, [locked.Id], cancellationToken);
            var fit = SubscriptionPeriod.Fit(
                new(locked, dates[locked.Id].ToList()), activity, sessionDate, today, closures);

            if (fit is not null && (!fit.ChangesDates || allowDateChange || requestedId is not null))
            {
                return (locked, fit, null);
            }

            if (requestedId is not null)
            {
                return (null, null, BookingFailure.SubscriptionUnavailable);
            }

            candidates.Remove(candidate);
        }
    }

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
                    reservation.Status != ReservationStatus.Cancelled &&
                    reservation.Status != ReservationStatus.LateCancelled,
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
