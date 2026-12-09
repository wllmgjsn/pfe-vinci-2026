namespace backend.Models;

public class Subscription
{
    public int Id { get; set; }

    public int ClientId { get; set; }
    public User Client { get; set; } = null!;

    public int PlanId { get; set; }
    public SubscriptionPlan Plan { get; set; } = null!;

    public DateTime PurchasedAt { get; set; } = DateTime.UtcNow;
	public decimal PricePaid { get; set; }       // price at purchase time, kept even if the plan changes later
    public DateOnly? StartDate { get; set; }     // day of the earliest booked session; null while a pack has no reservation
    public DateOnly? EndDate { get; set; }       // computed from the plan, editable by an admin (extend subscription)
    public bool HasCustomPeriod { get; set; }
    public int ClosureDays { get; set; }         // days added to EndDate because the centre is closed
    public int SessionsUsed { get; set; }
    public int SecondarySessionsUsed { get; set; }
    public SubscriptionStatus Status { get; set; }
    public PaymentMethod PaymentMethod { get; set; }

    public int RemainingSessionsFor(ActivityType activity)
    {
        var used = activity == Plan.SecondaryActivityType
            ? SecondarySessionsUsed
            : SessionsUsed - SecondarySessionsUsed;
        return Math.Max(0, Plan.SessionCountFor(activity) - used);
    }

    public void UseSession(ActivityType activity)
    {
        if (RemainingSessionsFor(activity) <= 0)
        {
            throw new InvalidOperationException($"Aucun crédit restant pour {activity}.");
        }

        SessionsUsed++;
        if (activity == Plan.SecondaryActivityType)
        {
            SecondarySessionsUsed++;
        }
    }

    public void RestoreSession(ActivityType activity)
    {
        SessionsUsed = Math.Max(0, SessionsUsed - 1);
        if (activity == Plan.SecondaryActivityType)
        {
            SecondarySessionsUsed = Math.Max(0, SecondarySessionsUsed - 1);
        }
    }
}