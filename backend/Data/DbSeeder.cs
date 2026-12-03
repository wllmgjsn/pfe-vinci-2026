using backend.Models;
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
    public ActivityType ActivityType { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int SessionCount { get; set; }
    public int ValidityDuration { get; set; }
    public DurationUnit DurationUnit { get; set; }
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

        var seedSubscriptionPlans = configuration.GetSection("Seed:SubscriptionPlans").Get<List<SeedSubscriptionPlan>>() ?? [];

        foreach (var seed in seedSubscriptionPlans)
        {
            var name = seed.Name.Trim();

            if (name.Length == 0 || name.Length > 100 || seed.Price < 0 ||
                seed.SessionCount <= 0 || seed.ValidityDuration < 0)
            {
                logger.LogWarning("Formule par défaut ignorée : ses données sont invalides.");
                continue;
            }

            var matchingPlans = await db.SubscriptionPlans
                .Where(plan =>
                    plan.ActivityType == seed.ActivityType &&
                    plan.Name == name &&
                    plan.SessionCount == seed.SessionCount &&
                    plan.ValidityDuration == seed.ValidityDuration &&
                    plan.DurationUnit == seed.DurationUnit)
                .ToListAsync(cancellationToken);

            var matchingPrice = matchingPlans.SingleOrDefault(plan => plan.Price == seed.Price);
            foreach (var oldPlan in matchingPlans.Where(plan => plan.IsActive && plan.Price != seed.Price))
            {
                oldPlan.IsActive = false;
            }

            if (matchingPrice is not null)
            {
                matchingPrice.IsActive = true;
                continue;
            }

            db.SubscriptionPlans.Add(new SubscriptionPlan
            {
                ActivityType = seed.ActivityType,
                Name = name,
                Price = seed.Price,
                SessionCount = seed.SessionCount,
                ValidityDuration = seed.ValidityDuration,
                DurationUnit = seed.DurationUnit
            });

            logger.LogInformation("Formule par défaut créée : {ActivityType} - {Name}", seed.ActivityType, name);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}