using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PurchaseStatus { Ok, PlanNotFound, SessionDateRequired, NoSessionOnDate }

public sealed record PurchaseResult(PurchaseStatus Status, PurchaseSummaryResponse? Summary = null);

public enum PendingPurchaseStatus { Ok, NotFound, NotPending }

public sealed record PendingPurchaseResult(PendingPurchaseStatus Status, PaymentResponse? Payment = null);

public class SubscriptionPurchaseService
{
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    private readonly AppDbContext _db;
    private readonly SubscriptionService _subscriptionService;

    public SubscriptionPurchaseService(AppDbContext db, SubscriptionService subscriptionService)
    {
        _db = db;
        _subscriptionService = subscriptionService;
    }

    // Shows the price and validity dates before buying. Saves nothing.
    public async Task<PurchaseResult> PreviewAsync(
        int clientId, PurchaseSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var plan = await FindPlanAsync(request.PlanId, cancellationToken);
        if (plan is null)
        {
            return new(PurchaseStatus.PlanNotFound);
        }

        var dateStatus = await CheckSessionDateAsync(plan, request.SessionDate, cancellationToken);
        if (dateStatus != PurchaseStatus.Ok)
        {
            return new(dateStatus);
        }

        return new(PurchaseStatus.Ok, await BuildSummaryAsync(clientId, plan, request.SessionDate, null, cancellationToken));
    }

    // Creates the purchase, waiting for payment. The price always comes from the plan.
    public async Task<PurchaseResult> CreateAsync(
        int clientId, PurchaseSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var plan = await FindPlanAsync(request.PlanId, cancellationToken);
        if (plan is null)
        {
            return new(PurchaseStatus.PlanNotFound);
        }

        var dateStatus = await CheckSessionDateAsync(plan, request.SessionDate, cancellationToken);
        if (dateStatus != PurchaseStatus.Ok)
        {
            return new(dateStatus);
        }

        var sessionDate = IsOneOff(plan) ? request.SessionDate : null;
        var subscription = new Subscription
        {
            ClientId = clientId,
            PlanId = plan.Id,
            PricePaid = plan.Price,
            StartDate = sessionDate,
            EndDate = sessionDate,
            Status = SubscriptionStatus.PendingPayment,
            PaymentMethod = PaymentMethod.Online,
            PurchasedAt = DateTime.UtcNow
        };
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync(cancellationToken);

        return new(PurchaseStatus.Ok, await BuildSummaryAsync(clientId, plan, sessionDate, subscription.Id, cancellationToken));
    }

    // Simulated online payment: always accepted.
    public async Task<PendingPurchaseResult> SimulatePaymentAsync(
        int clientId, int subscriptionId, CancellationToken cancellationToken = default)
    {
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
        return new(PendingPurchaseStatus.Ok, new PaymentResponse(
            subscription.Id, subscription.Status.ToString(), subscription.StartDate, subscription.EndDate));
    }

    // Deletes an unpaid purchase.
    public async Task<PendingPurchaseResult> CancelAsync(
        int clientId, int subscriptionId, CancellationToken cancellationToken = default)
    {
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
        return new(PendingPurchaseStatus.Ok);
    }

    // Same plans as the /formules page.
    private Task<SubscriptionPlan?> FindPlanAsync(int planId, CancellationToken cancellationToken) =>
        _db.SubscriptionPlans.SingleOrDefaultAsync(
            plan => plan.Id == planId && plan.IsActive && plan.ActivityType == ActivityType.Aquabike,
            cancellationToken);

    // A one-off session needs a date with a session still to come.
    private async Task<PurchaseStatus> CheckSessionDateAsync(
        SubscriptionPlan plan, DateOnly? sessionDate, CancellationToken cancellationToken)
    {
        if (!IsOneOff(plan))
        {
            return PurchaseStatus.Ok;
        }

        if (sessionDate is null)
        {
            return PurchaseStatus.SessionDateRequired;
        }

        var dayStart = ToUtc(sessionDate.Value);
        var dayEnd = ToUtc(sessionDate.Value.AddDays(1));
        var from = dayStart > DateTime.UtcNow ? dayStart : DateTime.UtcNow;

        var hasSession = await _db.Sessions.AnyAsync(session =>
                session.ActivityType == plan.ActivityType &&
                session.Status == SessionStatus.Scheduled &&
                session.StartsAt > from &&
                session.StartsAt < dayEnd,
            cancellationToken);

        return hasSession ? PurchaseStatus.Ok : PurchaseStatus.NoSessionOnDate;
    }

    private async Task<PurchaseSummaryResponse> BuildSummaryAsync(
        int clientId, SubscriptionPlan plan, DateOnly? sessionDate, int? subscriptionId,
        CancellationToken cancellationToken)
    {
        var (isQueued, startDate) = IsOneOff(plan)
            ? (false, sessionDate!.Value)
            : await EstimateStartAsync(clientId, plan.ActivityType, cancellationToken);

        return new PurchaseSummaryResponse(
            subscriptionId,
            plan.Id,
            plan.Name,
            plan.Price,
            plan.SessionCount,
            isQueued,
            startDate,
            SubscriptionQueue.ComputeEndDate(plan, startDate));
    }

    // Waiting pack: starts at the latest the day after the current pack and the packs already waiting.
    private async Task<(bool IsQueued, DateOnly StartDate)> EstimateStartAsync(
        int clientId, ActivityType activityType, CancellationToken cancellationToken)
    {
        var today = SessionGenerator.TodayInBrussels();
        await SubscriptionQueue.PromoteNextAsync(_db, clientId, activityType, today, cancellationToken);

        var currentEnd = await _db.Subscriptions
            .Where(s =>
                s.ClientId == clientId &&
                s.Status == SubscriptionStatus.Active &&
                s.Plan.ActivityType == activityType &&
                s.Plan.ValidityDuration > 0 &&
                s.EndDate >= today &&
                s.SessionsUsed < s.Plan.SessionCount)
            .MaxAsync(s => s.EndDate, cancellationToken);

        if (currentEnd is null)
        {
            return (false, today);
        }

        var waitingPlans = await _db.Subscriptions
            .Where(s =>
                s.ClientId == clientId &&
                s.Status == SubscriptionStatus.Upcoming &&
                s.Plan.ActivityType == activityType)
            .OrderBy(s => s.PurchasedAt)
            .ThenBy(s => s.Id)
            .Select(s => s.Plan)
            .ToListAsync(cancellationToken);

        var start = currentEnd.Value.AddDays(1);
        foreach (var waitingPlan in waitingPlans)
        {
            start = SubscriptionQueue.ComputeEndDate(waitingPlan, start).AddDays(1);
        }

        return (true, start);
    }

    private static bool IsOneOff(SubscriptionPlan plan) => plan.ValidityDuration == 0;

    private static DateTime ToUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Brussels);
}