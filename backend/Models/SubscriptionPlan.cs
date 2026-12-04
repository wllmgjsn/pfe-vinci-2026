namespace backend.Models;

public class SubscriptionPlan
{
    public int Id { get; set; }
    public ActivityType ActivityType { get; set; }
    public required string Name { get; set; }        // e.g. "10 sessions - 5 weeks", "1 session"
    public decimal Price { get; set; }
    public int SessionCount { get; set; }
    public int ValidityDuration { get; set; }
    public DurationUnit DurationUnit { get; set; }

	// Prices change in 2027: old plans are deactivated instead of deleted,
    // because existing subscriptions still reference them.
    // Only active plans are offered for sale.
    public bool IsActive { get; set; } = true;
}