using System.Net;
using System.Text.RegularExpressions;
using backend.Data;
using backend.Models;
using backend.Security;
using backend.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Xunit;

namespace backend.Tests;

public sealed class PasswordResetServiceTests
{
    [Fact]
    public async Task ResetChangesThePasswordAndMakesTheLinkSingleUse()
    {
        await using var db = CreateDatabase();
        var user = await AddAccountAsync(db);
        var oldHash = user.PasswordHash;
        var emailSender = new CapturingEmailSender();
        var service = CreateService(db, emailSender, new TestTimeProvider());
        var oldPasswordVersion = PasswordHashVersion.Create(oldHash!);

        await service.RequestAsync(user.Email, CancellationToken.None);
        var token = ExtractToken(emailSender.Messages.Single());

        Assert.True(await service.ResetPasswordAsync(token, "nouveau-secret", CancellationToken.None));
        Assert.NotEqual(oldHash, user.PasswordHash);
        Assert.False(PasswordHashVersion.Matches(oldPasswordVersion, user.PasswordHash));
        Assert.True(PasswordHashVersion.Matches(
            PasswordHashVersion.Create(user.PasswordHash!),
            user.PasswordHash));
        Assert.Equal(
            PasswordVerificationResult.Failed,
            new PasswordHasher<User>().VerifyHashedPassword(user, user.PasswordHash!, "ancien-secret"));
        Assert.NotEqual(
            PasswordVerificationResult.Failed,
            new PasswordHasher<User>().VerifyHashedPassword(user, user.PasswordHash!, "nouveau-secret"));
        Assert.False(await service.ResetPasswordAsync(token, "autre-secret", CancellationToken.None));
    }

    [Fact]
    public async Task ResetRejectsAnExpiredLink()
    {
        await using var db = CreateDatabase();
        var user = await AddAccountAsync(db);
        var emailSender = new CapturingEmailSender();
        var clock = new TestTimeProvider();
        var service = CreateService(db, emailSender, clock);

        await service.RequestAsync(user.Email, CancellationToken.None);
        var token = ExtractToken(emailSender.Messages.Single());
        clock.Advance(TimeSpan.FromMinutes(31));

        Assert.False(await service.ResetPasswordAsync(token, "nouveau-secret", CancellationToken.None));
        Assert.NotEqual(
            PasswordVerificationResult.Failed,
            new PasswordHasher<User>().VerifyHashedPassword(user, user.PasswordHash!, "ancien-secret"));
    }

    [Fact]
    public async Task RequestDoesNotSendEmailForUnknownOrPasswordlessAccounts()
    {
        await using var db = CreateDatabase();
        db.Users.Add(new User
        {
            Role = Role.Client,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = "sans-mot-de-passe@example.com"
        });
        await db.SaveChangesAsync();
        var emailSender = new CapturingEmailSender();
        var service = CreateService(db, emailSender, new TestTimeProvider());

        await service.RequestAsync("absent@example.com", CancellationToken.None);
        await service.RequestAsync("sans-mot-de-passe@example.com", CancellationToken.None);

        Assert.Empty(emailSender.Messages);
    }

    [Fact]
    public async Task ConcurrentPasswordChangesUseOptimisticConcurrency()
    {
        var options = CreateDatabaseOptions(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot());
        await using (var setup = new AppDbContext(options))
        {
            await AddAccountAsync(setup);
        }

        await using var firstDb = new AppDbContext(options);
        await using var secondDb = new AppDbContext(options);
        var first = await firstDb.Users.SingleAsync();
        var second = await secondDb.Users.SingleAsync();

        first.PasswordHash = "first-new-hash";
        second.PasswordHash = "second-new-hash";
        await firstDb.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondDb.SaveChangesAsync());
    }

    private static PasswordResetService CreateService(
        AppDbContext db,
        CapturingEmailSender emailSender,
        TestTimeProvider timeProvider)
    {
        var provider = new EphemeralDataProtectionProvider();
        return new PasswordResetService(
            db,
            new PasswordHasher<User>(),
            emailSender,
            provider,
            Options.Create(new PasswordResetOptions { FrontendBaseUrl = "https://kineline.example" }),
            timeProvider);
    }

    private static async Task<User> AddAccountAsync(AppDbContext db)
    {
        var user = new User
        {
            Role = Role.Client,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = "client@example.com"
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "ancien-secret");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static string ExtractToken(EmailMessage message)
    {
        var match = Regex.Match(message.HtmlBody, "href=\"([^\"]+)\"");
        Assert.True(match.Success);
        var url = new Uri(WebUtility.HtmlDecode(match.Groups[1].Value));
        Assert.StartsWith("#token=", url.Fragment);
        return Uri.UnescapeDataString(url.Fragment["#token=".Length..]);
    }

    private static AppDbContext CreateDatabase() =>
        new(CreateDatabaseOptions(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot()));

    private static DbContextOptions<AppDbContext> CreateDatabaseOptions(
        string name,
        InMemoryDatabaseRoot root) =>
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name, root)
            .Options;

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class TestTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now = _now.Add(duration);
    }
}
