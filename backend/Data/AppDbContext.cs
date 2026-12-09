using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // ===== One DbSet = one table =====
    public DbSet<User> Users => Set<User>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<TimeSlot> TimeSlots => Set<TimeSlot>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Closure> Closures => Set<Closure>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Justificatif> Justificatifs => Set<Justificatif>();

    // ===== Global rule: every enum is stored as text ("Client", not 1) =====
    protected override void ConfigureConventions(ModelConfigurationBuilder cb)
    {
        cb.Properties<Role>().HaveConversion<string>().HaveMaxLength(20);
        cb.Properties<ActivityType>().HaveConversion<string>().HaveMaxLength(20);
        cb.Properties<DurationUnit>().HaveConversion<string>().HaveMaxLength(10);
        cb.Properties<SubscriptionStatus>().HaveConversion<string>().HaveMaxLength(20);
        cb.Properties<PaymentMethod>().HaveConversion<string>().HaveMaxLength(10);
        cb.Properties<SessionStatus>().HaveConversion<string>().HaveMaxLength(10);
        cb.Properties<ReservationStatus>().HaveConversion<string>().HaveMaxLength(20);
        cb.Properties<DayOfWeek>().HaveConversion<string>().HaveMaxLength(10);
    }

    // ===== Table-by-table rules =====
    protected override void OnModelCreating(ModelBuilder mb)
    {
        // ---------- Users ----------
        mb.Entity<User>(e =>
        {
            e.Property(u => u.LastName).HasMaxLength(50);
            e.Property(u => u.FirstName).HasMaxLength(50);
            e.Property(u => u.Email).HasMaxLength(255);
            e.Property(u => u.PhoneNumber).HasMaxLength(20);
            e.Property(u => u.PasswordHash).HasMaxLength(255).IsConcurrencyToken();
            e.Property(u => u.IsActive).HasDefaultValue(true);
            e.Property(u => u.IsAnonymized).HasDefaultValue(false);
            e.Property(u => u.MustChangePassword).HasDefaultValue(false);
            e.Property(u => u.Address).HasMaxLength(255);

            e.HasIndex(u => u.Email).IsUnique();   // several NULLs allowed (guests without email)

            // A user must always be reachable (email or phone)
            e.ToTable(t => t.HasCheckConstraint("CK_User_Contact",
                "\"IsAnonymized\" OR \"Email\" IS NOT NULL OR \"PhoneNumber\" IS NOT NULL"));
        });

        // ---------- SubscriptionPlans ----------
        mb.Entity<SubscriptionPlan>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(100);
            e.Property(p => p.Price).HasPrecision(6, 2);   // up to 9999.99
            e.ToTable(t => t.HasCheckConstraint("CK_SubscriptionPlan_ActivityCredits",
                "(\"SecondaryActivityType\" IS NULL AND \"SecondarySessionCount\" = 0) OR " +
                "(\"SecondaryActivityType\" IS NOT NULL AND \"SecondarySessionCount\" > 0 " +
                "AND \"SecondarySessionCount\" < \"SessionCount\" " +
                "AND \"SecondaryActivityType\" <> \"ActivityType\")"));
        });

        // ---------- Subscriptions ----------
        mb.Entity<Subscription>(e =>
        {
            e.Property(s => s.PricePaid).HasPrecision(6, 2);
            e.ToTable(t => t.HasCheckConstraint("CK_Subscription_SecondarySessionsUsed",
                "\"SecondarySessionsUsed\" >= 0 AND \"SecondarySessionsUsed\" <= \"SessionsUsed\""));

            // Restrict: a client or a plan with subscriptions cannot be deleted (keeps history)
            e.HasOne(s => s.Client).WithMany(u => u.Subscriptions)
             .HasForeignKey(s => s.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(s => s.Plan).WithMany()
             .HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------- Sessions ----------
        mb.Entity<Session>(e =>
        {
            e.Property(s => s.CancellationReason).HasMaxLength(255);

            e.HasOne(s => s.TimeSlot).WithMany()
             .HasForeignKey(s => s.TimeSlotId).OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(s => s.StartsAt);   // faster schedule queries by date
        });

        // ---------- Reservations ----------
        mb.Entity<Reservation>(e =>
        {
            e.HasKey(r => new { r.ClientId, r.SessionId });   // composite primary key

            e.HasOne(r => r.Client).WithMany(u => u.Reservations)
             .HasForeignKey(r => r.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Session).WithMany(s => s.Reservations)
             .HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(r => r.Subscription).WithMany()
             .HasForeignKey(r => r.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------- Justificatifs ----------
        mb.Entity<Justificatif>(e =>
        {
            e.HasKey(j => new { j.ClientId, j.SessionId });
            e.HasOne(j => j.Reservation).WithOne()
             .HasForeignKey<Justificatif>(j => new { j.ClientId, j.SessionId })
             .OnDelete(DeleteBehavior.Cascade);
            e.Property(j => j.Comment).HasMaxLength(500);
            e.Property(j => j.ProofContentType).HasMaxLength(100);
        });

        // ---------- Closures ----------
        mb.Entity<Closure>(e =>
        {
            e.Property(c => c.Reason).HasMaxLength(255);
            e.ToTable(t => t.HasCheckConstraint("CK_Closure_Dates",
                "\"EndDate\" >= \"StartDate\""));
        });

        // ---------- Notifications ----------
        mb.Entity<Notification>(e =>
        {
            e.Property(n => n.Message).HasMaxLength(Notification.MaxMessageLength);

            // Cascade: a user's notifications are deleted with them
            e.HasOne(n => n.Recipient).WithMany()
             .HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}