using backend.Models;

namespace backend.Contracts.Subscriptions;

// Plans in the order of purchase; the same plan can appear several times.
// PaymentMethod: Cash or Card (terminal).
// OneOffSessionIds: the session to book for each one-off plan, in the order of PlanIds.
public sealed record CashSaleRequest(IReadOnlyList<int>? PlanIds, PaymentMethod? PaymentMethod,
    IReadOnlyList<int>? OneOffSessionIds = null);
