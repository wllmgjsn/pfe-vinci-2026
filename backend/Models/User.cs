namespace backend.Models;

public class User
{
    public int Id { get; set; }
    public Role Role { get; set; }
    public required string LastName { get; set; }
    public required string FirstName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? PasswordHash { get; set; }   // null = guest, cannot log in
    public bool IsActive { get; set; } = true;
    public bool IsAnonymized { get; set; }
    public bool MustChangePassword { get; set; }
    public DateOnly? BirthDate { get; set; }
    public string? Address { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Reservation> Reservations { get; set; } = [];
    public List<Subscription> Subscriptions { get; set; } = [];
}