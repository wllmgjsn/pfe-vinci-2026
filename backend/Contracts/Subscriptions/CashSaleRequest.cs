using backend.Models;

namespace backend.Contracts.Subscriptions;

// Plans in the order of purchase; the same plan can appear several times.
// PaymentMethod: Cash or Card (terminal).
// OneOffDates: one date per one-off session, in the order of PlanIds. Missing means today.
public sealed record CashSaleRequest(IReadOnlyList<int>? PlanIds, PaymentMethod? PaymentMethod,
    IReadOnlyList<DateOnly>? OneOffDates = null);
