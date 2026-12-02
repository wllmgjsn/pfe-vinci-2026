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
}