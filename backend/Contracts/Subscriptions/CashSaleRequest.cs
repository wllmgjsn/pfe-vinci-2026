using backend.Models;

namespace backend.Contracts.Subscriptions;

// Plans in the order of purchase; the same plan can appear several times.
// PaymentMethod: Cash or Card (terminal).
public sealed record CashSaleRequest(IReadOnlyList<int>? PlanIds, PaymentMethod? PaymentMethod);
