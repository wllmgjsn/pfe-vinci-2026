using System.Globalization;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace backend.Data;

public sealed class SeedUser
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public Role Role { get; set; } = Role.Admin;
    public string PhoneNumber { get; set; } = "";
}

public sealed class SeedSubscriptionPlan
{
    public ActivityType ActivityType { get; set; } = ActivityType.Aquabike;
    public ActivityType? SecondaryActivityType { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int SessionCount { get; set; }
    public int SecondarySessionCount { get; set; }
    public int ValidityDuration { get; set; }
    public DurationUnit DurationUnit { get; set; } = DurationUnit.Week;
    public bool IsActive { get; set; } = true;
}

public sealed class SeedSubscription
{
    public string ClientEmail { get; set; } = "";
    public ActivityType ActivityType { get; set; } = ActivityType.Aquabike;
    public string PlanName { get; set; } = "";
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Online;
    public int SessionsUsed { get; set; }
}

public sealed class SeedTimeSlot
{
    public ActivityType ActivityType { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public List<string> StartTimes { get; set; } = [];   // "18:30", "19:30"...
}

public sealed class SeedAttendanceReservation
{
    public string ClientEmail { get; set; } = "";
}

public sealed class SeedFullSession
{
    public ActivityType ActivityType { get; set; } = ActivityType.Aquabike;
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Wednesday;
    public string StartTime { get; set; } = "";   // "18:30"
}

public sealed class SeedPlanningReminder
{
    public string Time { get; set; } = "08:00";   // Brussels time shown on the notification
}

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedUsers = configuration.GetSection("Seed:Users").Get<List<SeedUser>>() ?? [];

        foreach (var seed in seedUsers)
        {
            var email = seed.Email?.Trim().ToLowerInvariant() ?? "";
            var phoneNumber = seed.PhoneNumber?.Trim() ?? "";
            var password = seed.Password ?? "";
            var firstName = seed.FirstName.Trim();
            var lastName = seed.LastName.Trim();

            // Staff need an e-mail and a password to log in. A client only needs an e-mail or a
            // phone number: without a password, the profile exists but cannot log in.
            var hasContact = email.Length > 0 || phoneNumber.Length > 0;
            var needsLogin = seed.Role != Role.Client;
            if (!hasContact
                || (needsLogin && (email.Length == 0 || password.Length == 0))
                || (password.Length > 0 && (password.Length < 8 || email.Length == 0)))
            {
                logger.LogWarning("Utilisateur par défaut ignoré : contact manquant ou mot de passe invalide ({FirstName} {LastName}).", firstName, lastName);
                continue;
            }

            var exists = email.Length > 0
                ? await db.Users.AnyAsync(user => user.Email == email, cancellationToken)
                : await db.Users.AnyAsync(
                    user => user.Email == null && user.PhoneNumber == phoneNumber
                        && user.FirstName == firstName && user.LastName == lastName,
                    cancellationToken);
            if (exists)
            {
                continue;
            }

            var user = new User
            {
                Role = seed.Role,
                FirstName = firstName,
                LastName = lastName,
                Email = email.Length == 0 ? null : email,
                PhoneNumber = phoneNumber.Length == 0 ? null : phoneNumber,
            };
            if (password.Length > 0)
            {
                user.PasswordHash = passwordHasher.HashPassword(user, password);
            }
            db.Users.Add(user);

            logger.LogInformation("Utilisateur par défaut créé : {Contact} ({Role})", email.Length > 0 ? email : phoneNumber, seed.Role);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    // Configured plans can be added later without overwriting existing plans. Price changes
    // deactivate the old plan and create a new one, preserving subscriptions that reference it.
    public static async Task SeedSubscriptionPlansAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedPlans = configuration.GetSection("Seed:SubscriptionPlans").Get<List<SeedSubscriptionPlan>>() ?? [];

        foreach (var seed in seedPlans)
        {
            var name = seed.Name.Trim();

            // ValidityDuration 0 = single session, only valid for the booked session's date
            if (name.Length == 0 || seed.Price < 0 || seed.SessionCount < 1 || seed.ValidityDuration < 0
                || (seed.SecondaryActivityType is null && seed.SecondarySessionCount != 0)
                || (seed.SecondaryActivityType is { } secondary
                    && (secondary == seed.ActivityType || seed.SecondarySessionCount < 1
                        || seed.SecondarySessionCount >= seed.SessionCount || seed.ValidityDuration == 0)))
            {
                logger.LogWarning("Formule par défaut ignorée : nom vide, prix négatif, nombre de séances ou durée de validité invalide ({Name}).", name);
                continue;
            }

            if (await db.SubscriptionPlans.AnyAsync(
                    plan => plan.ActivityType == seed.ActivityType
                        && plan.SecondaryActivityType == seed.SecondaryActivityType
                        && plan.Name == name,
                    cancellationToken))
            {
                continue;
            }

            db.SubscriptionPlans.Add(new SubscriptionPlan
            {
                ActivityType = seed.ActivityType,
                SecondaryActivityType = seed.SecondaryActivityType,
                Name = name,
                Price = seed.Price,
                SessionCount = seed.SessionCount,
                SecondarySessionCount = seed.SecondarySessionCount,
                ValidityDuration = seed.ValidityDuration,
                DurationUnit = seed.DurationUnit,
                IsActive = seed.IsActive
            });

            logger.LogInformation("Formule par défaut créée : {Name} ({ActivityType}, {Price} €)", name, seed.ActivityType, seed.Price);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    // Paid subscriptions without a booking yet. Must run after users and plans are seeded.
    // A client who already has a subscription for the plan is skipped.
    public static async Task SeedSubscriptionsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedSubscriptions = configuration.GetSection("Seed:Subscriptions").Get<List<SeedSubscription>>() ?? [];
        foreach (var seed in seedSubscriptions)
        {
            var email = seed.ClientEmail.Trim().ToLowerInvariant();
            var planName = seed.PlanName.Trim();

            var client = await db.Users.SingleOrDefaultAsync(user => user.Email == email, cancellationToken);
            var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(
                p => p.ActivityType == seed.ActivityType && p.Name == planName && p.IsActive, cancellationToken);

            if (client is null || plan is null || seed.SessionsUsed < 0 || seed.SessionsUsed > plan.SessionCount)
            {
                logger.LogWarning("Abonnement par défaut ignoré : client, formule ou nombre de séances utilisées invalide ({Email}, {PlanName}).", email, planName);
                continue;
            }

            if (await db.Subscriptions.AnyAsync(s => s.ClientId == client.Id && s.PlanId == plan.Id, cancellationToken))
            {
                continue;
            }

            db.Subscriptions.Add(new Subscription
            {
                ClientId = client.Id,
                PlanId = plan.Id,
                PricePaid = plan.Price,
                SessionsUsed = seed.SessionsUsed,
                Status = SubscriptionStatus.Inactive,
                PaymentMethod = seed.PaymentMethod
            });

            logger.LogInformation("Abonnement par défaut créé : {Email} ({PlanName}, {ActivityType})", email, planName, seed.ActivityType);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    // Time slots are seeded only once, when the table is still empty.
    // After that the admins manage the schedule.
    public static async Task SeedTimeSlotsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        if (await db.TimeSlots.AnyAsync(cancellationToken))
        {
            return;
        }

        var seedSlots = configuration.GetSection("Seed:TimeSlots").Get<List<SeedTimeSlot>>() ?? [];

        foreach (var seed in seedSlots)
        {
            foreach (var time in seed.StartTimes)
            {
                if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startTime))
                {
                    logger.LogWarning("Créneau par défaut ignoré : heure invalide « {Time} » ({ActivityType}, {Day}).", time, seed.ActivityType, seed.DayOfWeek);
                    continue;
                }

                db.TimeSlots.Add(new TimeSlot
                {
                    ActivityType = seed.ActivityType,
                    DayOfWeek = seed.DayOfWeek,
                    StartTime = startTime
                });
            }
        }

        var count = await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("{Count} créneaux par défaut créés.", count);
    }

    // Generates the first sessions from the time slots, over 2 months and 25 days: slightly less than
    // the 3-month booking horizon, so the admin is reminded to extend the schedule.
    // Runs only on an empty database: afterwards, the admin extends the schedule from the planning page.
    public static async Task SeedSessionsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Sessions.AnyAsync(cancellationToken))
        {
            return;
        }

        var generator = scope.ServiceProvider.GetRequiredService<SessionGenerator>();
        var today = SessionGenerator.TodayInBrussels();
        await generator.GenerateAsync(today, today.AddMonths(2).AddDays(25), cancellationToken);
    }

    public static async Task SeedAttendanceReservationAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(DbSeeder));

        var seed = configuration.GetSection("Seed:AttendanceReservation").Get<SeedAttendanceReservation>()
            ?? throw new InvalidOperationException("Seed:AttendanceReservation configuration is required.");
        var clientEmail = seed.ClientEmail.Trim().ToLowerInvariant();

        if (clientEmail.Length == 0)
        {
            throw new InvalidOperationException("Seed:AttendanceReservation:ClientEmail must not be empty.");
        }

        var client = await db.Users.SingleOrDefaultAsync(
            user => user.Email == clientEmail && user.Role == Role.Client,
            cancellationToken)
            ?? throw new InvalidOperationException(
                $"Attendance test client '{clientEmail}' was not found.");

        var session = await db.Sessions
            .Where(item => item.Status == SessionStatus.Scheduled)
            .OrderBy(item => item.StartsAt)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("No scheduled session is available for attendance test data.");

        var existingReservation = await db.Reservations.AnyAsync(
            reservation => reservation.ClientId == client.Id && reservation.SessionId == session.Id,
            cancellationToken);

        if (existingReservation)
        {
            return;
        }

        var plan = await db.SubscriptionPlans
            .Where(item =>
                item.ActivityType == session.ActivityType &&
                item.IsActive &&
                item.ValidityDuration > 0)
            .OrderBy(item => item.SessionCount)
            .ThenBy(item => item.ValidityDuration)
            .ThenBy(item => item.Name)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                $"No active subscription plan is available for {session.ActivityType}.");

        var startDate = SessionGenerator.TodayInBrussels();
        var endDate = plan.DurationUnit switch
        {
            DurationUnit.Week => startDate.AddDays(plan.ValidityDuration * 7),
            DurationUnit.Month => startDate.AddMonths(plan.ValidityDuration),
            _ => throw new InvalidOperationException($"Unsupported plan duration unit: {plan.DurationUnit}.")
        };
        var subscription = new Subscription
        {
            ClientId = client.Id,
            PlanId = plan.Id,
            PricePaid = plan.Price,
            StartDate = startDate,
            EndDate = endDate,
            SessionsUsed = 0,
            Status = SubscriptionStatus.Active,
            PaymentMethod = PaymentMethod.Online
        };

        db.Subscriptions.Add(subscription);
        db.Reservations.Add(new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            Subscription = subscription,
            Status = ReservationStatus.Confirmed
        });

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "Attendance test reservation created for {Email} in session {SessionId}.",
            clientEmail,
            session.Id);
    }

    // Fills the next session of the configured time slot up to its capacity, each client paying
    // with a single-session subscription. Skipped while an upcoming session of that slot is already full.
    public static async Task SeedFullSessionAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seed = configuration.GetSection("Seed:FullSession").Get<SeedFullSession>();
        if (seed is null)
        {
            return;
        }

        if (!TimeOnly.TryParseExact(seed.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startTime))
        {
            logger.LogWarning("Séance complète par défaut ignorée : heure invalide « {Time} ».", seed.StartTime);
            return;
        }

        var slot = await db.TimeSlots.FirstOrDefaultAsync(
            s => s.ActivityType == seed.ActivityType && s.DayOfWeek == seed.DayOfWeek && s.StartTime == startTime,
            cancellationToken);
        if (slot is null)
        {
            logger.LogWarning("Séance complète par défaut ignorée : créneau introuvable ({ActivityType}, {Day} {Time}).",
                seed.ActivityType, seed.DayOfWeek, seed.StartTime);
            return;
        }

        var now = DateTime.UtcNow;
        var upcoming = db.Sessions.Where(s => s.TimeSlotId == slot.Id && s.Status == SessionStatus.Scheduled && s.StartsAt > now);
        var occupied = SessionService.OccupiedPlaces(db.Reservations);

        if (await upcoming.AnyAsync(s => occupied.Count(r => r.SessionId == s.Id) >= s.MaxParticipants, cancellationToken))
        {
            return;
        }

        var session = await upcoming.OrderBy(s => s.StartsAt).FirstOrDefaultAsync(cancellationToken);
        var plan = await BookingService.SingleSessionPlans(db)
            .FirstOrDefaultAsync(p => p.ActivityType == seed.ActivityType, cancellationToken);
        if (session is null || plan is null)
        {
            logger.LogWarning("Séance complète par défaut ignorée : aucune séance à venir ou formule « 1 séance » introuvable.");
            return;
        }

        var missing = session.MaxParticipants - await occupied.CountAsync(r => r.SessionId == session.Id, cancellationToken);
        var clients = await db.Users
            .Where(u => u.Role == Role.Client && u.IsActive && !u.IsAnonymized
                && !db.Reservations.Any(r => r.ClientId == u.Id && r.SessionId == session.Id))
            .OrderBy(u => u.Id)
            .Take(missing)
            .ToListAsync(cancellationToken);

        if (clients.Count < missing)
        {
            logger.LogWarning("Séance complète par défaut : seulement {Count} clients disponibles pour {Missing} places.", clients.Count, missing);
        }

        var sessionDate = SessionGenerator.DateInBrussels(session.StartsAt);
        foreach (var client in clients)
        {
            var subscription = new Subscription
            {
                ClientId = client.Id,
                PlanId = plan.Id,
                PricePaid = plan.Price,
                StartDate = sessionDate,
                EndDate = sessionDate,
                SessionsUsed = 1,
                Status = SubscriptionStatus.Active,
                PaymentMethod = PaymentMethod.Online
            };
            db.Subscriptions.Add(subscription);
            db.Reservations.Add(new Reservation
            {
                ClientId = client.Id,
                SessionId = session.Id,
                Subscription = subscription,
                Status = ReservationStatus.Confirmed
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Séance complète par défaut : {Count} réservations ajoutées à la séance {SessionId} ({StartsAt}).",
            clients.Count, session.Id, session.StartsAt);
    }

    // Adds today's planning reminder for the admins, dated at the configured time, as if the daily check
    // had run (PlanningReminderWorker only runs at 08:00 while the app is up). Skipped when the planning is
    // long enough, when today's reminder already exists, or before that time.
    public static async Task SeedPlanningReminderAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seed = configuration.GetSection("Seed:PlanningReminder").Get<SeedPlanningReminder>();
        if (seed is null)
        {
            return;
        }

        if (!TimeOnly.TryParseExact(seed.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            logger.LogWarning("Rappel de planning par défaut ignoré : heure invalide « {Time} ».", seed.Time);
            return;
        }

        var today = SessionGenerator.TodayInBrussels();
        var sentAt = SessionGenerator.ToUtc(today, time);
        if (DateTime.UtcNow < sentAt)
        {
            return;
        }

        var coverage = await scope.ServiceProvider.GetRequiredService<PlanningCoverageService>()
            .GetCoverageAsync(cancellationToken);
        if (coverage.IsSufficient)
        {
            return;
        }

        var dayStart = SessionGenerator.ToUtc(today, TimeOnly.MinValue);
        var dayEnd = SessionGenerator.ToUtc(today.AddDays(1), TimeOnly.MinValue);
        if (await db.Notifications.AnyAsync(
                n => n.Message.EndsWith(PlanningCoverageService.ReminderEnding) && n.CreatedAt >= dayStart && n.CreatedAt < dayEnd,
                cancellationToken))
        {
            return;
        }

        await NotificationCenter.NotifyAdminsAsync(
            db, PlanningCoverageService.ReminderMessage(coverage.CoveredUntil), cancellationToken);
        foreach (var added in db.ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added))
        {
            added.Entity.CreatedAt = sentAt;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Rappel de planning par défaut ajouté pour les admins, daté du {SentAt}.", sentAt);
    }
}