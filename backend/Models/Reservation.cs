namespace backend.Models;

public class Reservation
{
    // Composite primary key (ClientId + SessionId), configured in AppDbContext:
    // a client has at most one reservation per session.
    // If they cancel and book again, the same row goes back from Cancelled to Confirmed.

    public int ClientId { get; set; }
    public User Client { get; set; } = null!;

    public int SessionId { get; set; }
    public Session Session { get; set; } = null!;

    public int SubscriptionId { get; set; }              // subscription that was charged (credited back on cancellation)
    public Subscription Subscription { get; set; } = null!;

    public ReservationStatus Status { get; set; } = ReservationStatus.Confirmed;
    public DateTime ReservedAt { get; set; } = DateTime.UtcNow;
}