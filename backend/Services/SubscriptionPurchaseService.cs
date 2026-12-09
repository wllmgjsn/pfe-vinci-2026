using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PurchaseStatus { Ok, PlanNotFound, ClientNotFound }

public sealed record PurchaseResult(PurchaseStatus Status, PurchaseSummaryResponse? Summary = null);

public enum PendingPurchaseStatus { Ok, NotFound, NotPending }

public sealed record PendingPurchaseResult(PendingPurchaseStatus Status, PaymentResponse? Payment = null);

public enum CashSaleStatus
{
    Ok, ClientNotFound, InvalidPlans, InvalidPaymentMethod, InvalidSessions, SessionFull, AlreadyBooked
}

public class SubscriptionPurchaseService
{
    private readonly AppDbContext _db;
    private readonly SubscriptionService _subscriptionService;

    private readonly SessionService _sessionService;

    public SubscriptionPurchaseService(
        AppDbContext db, SubscriptionService subscriptionService, SessionService sessionService)
    {
        _db = db;
        _subscriptionService = subscriptionService;
        _sessionService = sessionService;
    }

    // Shows the price and validity before buying. Saves nothing.
    public async Task<PurchaseResult> PreviewAsync(
        PurchaseSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var plan = await FindPlanAsync(request.PlanId, cancellationToken);
        if (plan is null)
        {
            return new(PurchaseStatus.PlanNotFound);
        }

        return new(PurchaseStatus.Ok, BuildSummary(plan, null));
    }

    // Creates the purchase, waiting for payment. The price always comes from the plan.
    public async Task<PurchaseResult> CreateAsync(
        int clientId, PurchaseSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return new(PurchaseStatus.ClientNotFound);
        }

        var plan = await FindPlanAsync(request.PlanId, cancellationToken);
        if (plan is null)
        {
            return new(PurchaseStatus.PlanNotFound);
        }

        var subscription = new Subscription
        {
            ClientId = clientId,
            PlanId = plan.Id,
            PricePaid = plan.Price,
            Status = SubscriptionStatus.PendingPayment,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow
        };
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new(PurchaseStatus.Ok, BuildSummary(plan, subscription.Id));
    }

    // Simulated online payment: always accepted.
    public async Task<PendingPurchaseResult> SimulatePaymentAsync(
        int clientId, int subscriptionId, CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return new(PendingPurchaseStatus.NotFound);
        }

        var isOwnPurchase = await _db.Subscriptions.AnyAsync(
            s => s.Id == subscriptionId && s.ClientId == clientId, cancellationToken);
        if (!isOwnPurchase)
        {
            return new(PendingPurchaseStatus.NotFound);
        }

        var result = await _subscriptionService.ConfirmPaymentAsync(subscriptionId, cancellationToken);
        if (result.Status == PaymentConfirmationStatus.NotPending)
        {
            return new(PendingPurchaseStatus.NotPending);
        }

        var subscription = result.Subscription!;
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(PendingPurchaseStatus.Ok, new PaymentResponse(
            subscription.Id, subscription.Status.ToString(), subscription.StartDate, subscription.EndDate));
    }

    // Deletes an unpaid purchase.
    public async Task<PendingPurchaseResult> CancelAsync(
        int clientId, int subscriptionId, CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return new(PendingPurchaseStatus.NotFound);
        }

        var subscription = await _db.Subscriptions.SingleOrDefaultAsync(
            s => s.Id == subscriptionId && s.ClientId == clientId, cancellationToken);
        if (subscription is null)
        {
            return new(PendingPurchaseStatus.NotFound);
        }

        if (subscription.Status != SubscriptionStatus.PendingPayment)
        {
            return new(PendingPurchaseStatus.NotPending);
        }

        _db.Subscriptions.Remove(subscription);
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new(PendingPurchaseStatus.Ok);
    }

    // Counter sale: already paid, in cash or by card on the terminal. A one-off session is booked at once.
    // Every plan and booking is saved, or none of them.
    public async Task<CashSaleStatus> SellForCashAsync(
        int clientId, CashSaleRequest request, CancellationToken cancellationToken = default)
    {
        if (request.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            return CashSaleStatus.InvalidPaymentMethod;
        }

        var planIds = request.PlanIds ?? [];
        var plans = await _db.SubscriptionPlans
            .Where(plan => planIds.Contains(plan.Id) && plan.IsActive)
            .ToDictionaryAsync(plan => plan.Id, cancellationToken);
        if (planIds.Count == 0 || planIds.Any(planId => !plans.ContainsKey(planId)))
        {
            return CashSaleStatus.InvalidPlans;
        }

        var oneOffPlans = planIds.Select(planId => plans[planId])
            .Where(plan => plan.ValidityDuration == 0)
            .ToList();
        var sessionIds = request.OneOffSessionIds ?? [];
        if (sessionIds.Count != oneOffPlans.Count)
        {
            return CashSaleStatus.InvalidSessions;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        if (await ClientAccountAccess.LockActiveClientAsync(_db, clientId, cancellationToken) is null)
        {
            return CashSaleStatus.ClientNotFound;
        }

        // Every session is locked and checked before anything is written.
        var (sessions, failure) = await LockSessionsToBookAsync(clientId, oneOffPlans, sessionIds, cancellationToken);
        if (failure is not null)
        {
            return failure.Value;
        }

        var nextSession = 0;
        var purchased = new List<string>();

        // One at a time: the order of payment is the order in which the packs are used.
        foreach (var plan in planIds.Select(planId => plans[planId]))
        {
            // A one-off session is only valid on the day of the session.
            var session = plan.ValidityDuration > 0 ? null : sessions[nextSession++];
            DateOnly? sessionDate = session is null ? null : SessionGenerator.DateInBrussels(session.StartsAt);
            var subscription = new Subscription
            {
                ClientId = clientId,
                Plan = plan,
                PricePaid = plan.Price,
                Status = SubscriptionStatus.PendingPayment,
                PaymentMethod = request.PaymentMethod.Value,
                StartDate = sessionDate,
                EndDate = sessionDate
            };
            _db.Subscriptions.Add(subscription);
            await _db.SaveChangesAsync(cancellationToken);
            await _subscriptionService.ConfirmPaymentAsync(subscription.Id, cancellationToken);

            if (session is not null)
            {
                await BookWithAsync(subscription, session, cancellationToken);
            }

            var activities = plan.SecondaryActivityType is { } secondary
                ? $"{plan.ActivityType} + {secondary}"
                : plan.ActivityType.ToString();
            purchased.Add(sessionDate is { } date
                ? $"{activities} · {plan.Name} le {date:dd'/'MM'/'yyyy}"
                : $"{activities} · {plan.Name}");
        }

        // The client was not there to see it on screen.
        var method = request.PaymentMethod == PaymentMethod.Cash ? "en espèces" : "par carte";
        await NotificationCenter.NotifyClientAsync(
            _db, clientId,
            $"Votre achat au comptoir a été enregistré (paiement {method}) : {string.Join(", ", purchased)}.",
            cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return CashSaleStatus.Ok;
    }

    // Locks in id order, then returns the sessions in the order of the one-off plans.
    private async Task<(List<Session> Sessions, CashSaleStatus? Failure)> LockSessionsToBookAsync(
        int clientId,
        IReadOnlyList<SubscriptionPlan> oneOffPlans,
        IReadOnlyList<int> sessionIds,
        CancellationToken cancellationToken)
    {
        // A client has at most one reservation per session.
        if (sessionIds.Distinct().Count() != sessionIds.Count)
        {
            return ([], CashSaleStatus.AlreadyBooked);
        }

        var locked = new Dictionary<int, Session>();
        foreach (var sessionId in sessionIds.Order())
        {
            var session = await _sessionService.LockSessionAsync(sessionId, cancellationToken);
            if (session is null || session.Status != SessionStatus.Scheduled || session.StartsAt <= DateTime.UtcNow)
            {
                return ([], CashSaleStatus.InvalidSessions);
            }

            locked.Add(sessionId, session);
        }

        var sessions = sessionIds.Select(sessionId => locked[sessionId]).ToList();
        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (session.ActivityType != oneOffPlans[index].ActivityType)
            {
                return ([], CashSaleStatus.InvalidSessions);
            }

            var occupied = SessionService.OccupiedPlaces(_db.Reservations).Where(r => r.SessionId == session.Id);
            if (await occupied.AnyAsync(r => r.ClientId == clientId, cancellationToken))
            {
                return ([], CashSaleStatus.AlreadyBooked);
            }

            if (await occupied.CountAsync(cancellationToken) >= session.MaxParticipants)
            {
                return ([], CashSaleStatus.SessionFull);
            }
        }

        return (sessions, null);
    }

    // Charges this subscription, not another one the client may have.
    private async Task BookWithAsync(
        Subscription subscription, Session session, CancellationToken cancellationToken)
    {
        // A cancelled reservation keeps its row, which is reused.
        var reservation = await _db.Reservations.FindAsync([subscription.ClientId, session.Id], cancellationToken);
        if (reservation is null)
        {
            reservation = new Reservation { ClientId = subscription.ClientId, SessionId = session.Id };
            _db.Reservations.Add(reservation);
        }

        await JustificatifService.RemoveForReservationAsync(
            _db, subscription.ClientId, session.Id, cancellationToken);
        reservation.SubscriptionId = subscription.Id;
        reservation.Status = ReservationStatus.Confirmed;
        reservation.ReservedAt = DateTime.UtcNow;
        subscription.UseSession(session.ActivityType);
        await _db.SaveChangesAsync(cancellationToken);
    }

    // Active activity packs only. One-off sessions are sold with the booking.
    private Task<SubscriptionPlan?> FindPlanAsync(int planId, CancellationToken cancellationToken) =>
        _db.SubscriptionPlans.SingleOrDefaultAsync(
            plan =>
                plan.Id == planId &&
                plan.IsActive &&
                plan.ValidityDuration > 0,
            cancellationToken);

    private static PurchaseSummaryResponse BuildSummary(SubscriptionPlan plan, int? subscriptionId) =>
        new(
            subscriptionId,
            plan.Id,
            plan.Name,
            plan.Price,
            plan.SessionCount,
            plan.ValidityDuration,
            plan.DurationUnit.ToString());
}
