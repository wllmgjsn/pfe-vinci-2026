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
    public string? StartDate { get; set; }   // "2026-12-16": the pack is already active from that day
}

public sealed class SeedTimeSlot
{
    public ActivityType ActivityType { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public List<string> StartTimes { get; set; } = [];   // "18:30", "19:30"...
}

public sealed class SeedReservation
{
    public ActivityType ActivityType { get; set; } = ActivityType.Aquabike;
    public string Date { get; set; } = "";   // "2026-12-14", Brussels time
    public string Time { get; set; } = "";   // "18:30", Brussels time
    public bool Underbooked { get; set; }   // cancelled by the automatic check, like UC50
    public List<SeedBooking> Clients { get; set; } = [];
}

public sealed class SeedBooking
{
    public string Client { get; set; } = "";   // e-mail, or phone number for a client without e-mail
    public string? PlanName { get; set; }   // pack seeded in Subscriptions; a paid single session otherwise
    public string? LateCancellationComment { get; set; }   // cancelled after the deadline, justification pending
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

    // Paid subscriptions. Without a start date, the pack has no booking yet; with one, it is already active
    // and the bookings of Seed:Reservations are charged to it. Must run after users and plans are seeded.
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

            DateOnly? startDate = null;
            if (seed.StartDate is { } start)
            {
                if (!DateOnly.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                {
                    logger.LogWarning("Abonnement par défaut ignoré : date de début invalide « {Date} » ({Email}).", start, email);
                    continue;
                }

                startDate = parsed;
            }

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
                // With a start date, the pack is already in use; without one, it waits for its first booking.
                Status = startDate is null ? SubscriptionStatus.Inactive : SubscriptionStatus.Active,
                StartDate = startDate,
                EndDate = startDate is { } from ? SubscriptionPeriod.ComputeEndDate(plan, from) : null,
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

    // Books the configured clients on precise sessions, found by activity, date and time in Brussels.
    // A missing session (a past day, before the sessions were generated) is created from its time slot.
    // Each client is charged to the named pack, or to a paid single session of the session's activity.
    // A client already booked on the session is skipped, so it can run at every startup.
    public static async Task SeedReservationsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedReservations = configuration.GetSection("Seed:Reservations").Get<List<SeedReservation>>() ?? [];
        foreach (var seed in seedReservations)
        {
            if (!DateOnly.TryParseExact(seed.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TimeOnly.TryParseExact(seed.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                logger.LogWarning("Réservations par défaut ignorées : date ou heure invalide ({Date} {Time}).", seed.Date, seed.Time);
                continue;
            }

            var session = await FindOrCreateSessionAsync(db, seed.ActivityType, date, time, cancellationToken);
            if (session.Status == SessionStatus.Cancelled)
            {
                continue;   // already cancelled at a previous startup
            }

            var added = 0;
            foreach (var booking in seed.Clients)
            {
                if (await AddBookingAsync(db, logger, session, date, booking, cancellationToken))
                {
                    added++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            if (added > 0)
            {
                logger.LogInformation("Réservations par défaut : {Count} client(s) ajouté(s) à la séance {ActivityType} du {Date} {Time}.",
                    added, seed.ActivityType, seed.Date, seed.Time);
            }

            if (seed.Underbooked)
            {
                await CancelAsUnderbookedAsync(scope.ServiceProvider, db, session, date, time, cancellationToken);
                logger.LogInformation("Séance {ActivityType} du {Date} {Time} annulée comme par le contrôle automatique.",
                    seed.ActivityType, seed.Date, seed.Time);
            }
        }
    }

    private static async Task<Session> FindOrCreateSessionAsync(
        AppDbContext db, ActivityType activity, DateOnly date, TimeOnly time, CancellationToken cancellationToken)
    {
        var startsAt = SessionGenerator.ToUtc(date, time);
        var session = await db.Sessions.FirstOrDefaultAsync(
            s => s.ActivityType == activity && s.StartsAt == startsAt, cancellationToken);
        if (session is not null)
        {
            return session;
        }

        var slot = await db.TimeSlots.FirstOrDefaultAsync(
            s => s.ActivityType == activity && s.DayOfWeek == date.DayOfWeek && s.StartTime == time, cancellationToken);
        session = new Session { ActivityType = activity, StartsAt = startsAt, TimeSlotId = slot?.Id };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
        return session;
    }

    private static async Task<bool> AddBookingAsync(
        AppDbContext db, ILogger logger, Session session, DateOnly date, SeedBooking booking, CancellationToken cancellationToken)
    {
        var key = booking.Client.Trim();
        var email = key.ToLowerInvariant();
        var client = await db.Users.FirstOrDefaultAsync(
            u => u.Role == Role.Client && (u.Email == email || u.PhoneNumber == key), cancellationToken);
        if (client is null)
        {
            logger.LogWarning("Réservation par défaut ignorée : client « {Client} » introuvable.", key);
            return false;
        }

        if (await db.Reservations.AnyAsync(r => r.ClientId == client.Id && r.SessionId == session.Id, cancellationToken))
        {
            return false;
        }

        var lateCancelled = booking.LateCancellationComment is not null;
        Subscription subscription;
        if (booking.PlanName is { } planName)
        {
            var pack = await db.Subscriptions.Include(s => s.Plan).FirstOrDefaultAsync(
                s => s.ClientId == client.Id && s.Plan.Name == planName.Trim() && s.Plan.ActivityType == session.ActivityType,
                cancellationToken);
            if (pack is null)
            {
                logger.LogWarning("Réservation par défaut ignorée : formule « {PlanName} » introuvable pour {Client}.", planName, key);
                return false;
            }

            pack.UseSession(session.ActivityType);
            subscription = pack;
        }
        else
        {
            var plan = await BookingService.SingleSessionPlans(db)
                .FirstOrDefaultAsync(p => p.ActivityType == session.ActivityType, cancellationToken);
            if (plan is null)
            {
                logger.LogWarning("Réservation par défaut ignorée : formule « 1 séance » introuvable ({ActivityType}).", session.ActivityType);
                return false;
            }

            // A late cancellation uses up the single session.
            subscription = new Subscription
            {
                ClientId = client.Id,
                PlanId = plan.Id,
                PricePaid = plan.Price,
                StartDate = date,
                EndDate = date,
                SessionsUsed = 1,
                Status = lateCancelled ? SubscriptionStatus.Expired : SubscriptionStatus.Active,
                PaymentMethod = PaymentMethod.Online
            };
            db.Subscriptions.Add(subscription);
        }

        var reservation = new Reservation
        {
            ClientId = client.Id,
            SessionId = session.Id,
            Subscription = subscription,
            Status = lateCancelled ? ReservationStatus.LateCancelled : ReservationStatus.Confirmed
        };
        db.Reservations.Add(reservation);

        if (lateCancelled)
        {
            db.Justificatifs.Add(new Justificatif
            {
                ClientId = client.Id,
                SessionId = session.Id,
                Reservation = reservation,
                Comment = booking.LateCancellationComment
            });
        }

        return true;
    }

    // Same result as the automatic check (UC50): refunds, notifications and reason, dated at the check time.
    private static async Task CancelAsUnderbookedAsync(
        IServiceProvider services, AppDbContext db, Session session, DateOnly date, TimeOnly time, CancellationToken cancellationToken)
    {
        var sessionService = services.GetRequiredService<SessionService>();
        var notified = await sessionService.CancelLoadedSessionAsync(
            session, SessionService.UnderbookedReason, cancellationToken, extendSubscriptions: true);
        await sessionService.NotifyStaffOfCancellationAsync(session, notified, SessionService.UnderbookedReason, cancellationToken);

        // Evening sessions are checked at 13:00 the same day, the others at 20:00 the day before.
        var checkedAt = time >= new TimeOnly(17, 0)
            ? SessionGenerator.ToUtc(date, SessionService.EveningSessionsCheckTime)
            : SessionGenerator.ToUtc(date.AddDays(-1), SessionService.MorningSessionsCheckTime);
        foreach (var added in db.ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added))
        {
            added.Entity.CreatedAt = checkedAt;
        }

        await db.SaveChangesAsync(cancellationToken);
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