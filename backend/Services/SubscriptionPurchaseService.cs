using backend.Contracts.Subscriptions;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public enum PurchaseStatus { Ok, PlanNotFound }

public sealed record PurchaseResult(PurchaseStatus Status, PurchaseSummaryResponse? Summary = null);

public enum PendingPurchaseStatus { Ok, NotFound, NotPending }

public sealed record PendingPurchaseResult(PendingPurchaseStatus Status, PaymentResponse? Payment = null);

public class SubscriptionPurchaseService
{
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

        return new(PurchaseStatus.Ok, await BuildSummaryAsync(clientId, plan, null, cancellationToken));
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

        return new(PurchaseStatus.Ok, await BuildSummaryAsync(clientId, plan, subscription.Id, cancellationToken));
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

    // Active Aquabike packs only. One-off sessions are sold with the booking.
    private Task<SubscriptionPlan?> FindPlanAsync(int planId, CancellationToken cancellationToken) =>
        _db.SubscriptionPlans.SingleOrDefaultAsync(
            plan =>
                plan.Id == planId &&
                plan.IsActive &&
                plan.ActivityType == ActivityType.Aquabike &&
                plan.ValidityDuration > 0,
            cancellationToken);

    private async Task<PurchaseSummaryResponse> BuildSummaryAsync(
        int clientId, SubscriptionPlan plan, int? subscriptionId, CancellationToken cancellationToken)
    {
        var (isQueued, startDate) = await EstimateStartAsync(clientId, plan.ActivityType, cancellationToken);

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
}