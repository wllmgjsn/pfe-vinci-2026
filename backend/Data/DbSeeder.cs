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
}

public sealed class SeedSubscriptionPlan
{
    public ActivityType ActivityType { get; set; } = ActivityType.Aquabike;
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int SessionCount { get; set; }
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

public static class DbSeeder
{
    public static async Task SeedUsersAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedUsers = configuration.GetSection("Seed:Users").Get<List<SeedUser>>() ?? [];

        foreach (var seed in seedUsers)
        {
            var email = seed.Email.Trim().ToLowerInvariant();

            if (email.Length == 0 || seed.Password.Length < 8)
            {
                logger.LogWarning("Utilisateur par défaut ignoré : email vide ou mot de passe de moins de 8 caractères.");
                continue;
            }

            if (await db.Users.AnyAsync(user => user.Email == email, cancellationToken))
            {
                continue;
            }

            var user = new User
            {
                Role = seed.Role,
                FirstName = seed.FirstName.Trim(),
                LastName = seed.LastName.Trim(),
                Email = email,
                PasswordHash = ""
            };
            user.PasswordHash = passwordHasher.HashPassword(user, seed.Password);
            db.Users.Add(user);

            logger.LogInformation("Utilisateur par défaut créé : {Email} ({Role})", email, seed.Role);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    // Plans are seeded only once, when the table is still empty.
    // After that they are managed by an admin: a price change (2027) deactivates the old plan
    // and creates a new one, so the seeder must never recreate or overwrite them.
    public static async Task SeedSubscriptionPlansAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        if (await db.SubscriptionPlans.AnyAsync(cancellationToken))
        {
            return;
        }

        var seedPlans = configuration.GetSection("Seed:SubscriptionPlans").Get<List<SeedSubscriptionPlan>>() ?? [];

        foreach (var seed in seedPlans)
        {
            var name = seed.Name.Trim();

            // ValidityDuration 0 = single session, only valid for the booked session's date
            if (name.Length == 0 || seed.Price < 0 || seed.SessionCount < 1 || seed.ValidityDuration < 0)
            {
                logger.LogWarning("Formule par défaut ignorée : nom vide, prix négatif, nombre de séances ou durée de validité invalide ({Name}).", name);
                continue;
            }

            db.SubscriptionPlans.Add(new SubscriptionPlan
            {
                ActivityType = seed.ActivityType,
                Name = name,
                Price = seed.Price,
                SessionCount = seed.SessionCount,
                ValidityDuration = seed.ValidityDuration,
                DurationUnit = seed.DurationUnit,
                IsActive = seed.IsActive
            });

            logger.LogInformation("Formule par défaut créée : {Name} ({ActivityType}, {Price} €)", name, seed.ActivityType, seed.Price);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    // Active subscriptions starting today. Must run after users and plans are seeded.
    // A client who already has a subscription for the plan is skipped.
    public static async Task SeedSubscriptionsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        var seedSubscriptions = configuration.GetSection("Seed:Subscriptions").Get<List<SeedSubscription>>() ?? [];
        var today = SessionGenerator.TodayInBrussels();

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
                StartDate = today,
                EndDate = plan.DurationUnit == DurationUnit.Week
                    ? today.AddDays(7 * plan.ValidityDuration)
                    : today.AddMonths(plan.ValidityDuration),
                SessionsUsed = seed.SessionsUsed,
                Status = SubscriptionStatus.Active,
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
                    // DefaultCoachId stays null until coaches exist
                });
            }
        }

        var count = await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("{Count} créneaux par défaut créés.", count);
    }

    // Generates the sessions of the next 12 months from the time slots.
    // Safe to run at every startup: existing sessions are skipped, only missing days are added.
    public static async Task SeedSessionsAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<SessionGenerator>();

        var today = SessionGenerator.TodayInBrussels();
        await generator.GenerateAsync(today, today.AddYears(1).AddDays(-1), cancellationToken);
    }
}