using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace backend.Tests;

// UC51: clients with an email address get a mail, the students call the others.
public sealed class SessionCancellationContactTests
{
    private static readonly TimeZoneInfo Brussels =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    private static readonly DateOnly SessionDay = SessionGenerator.TodayInBrussels().AddDays(10);

    [Fact]
    public async Task CancellingASessionEmailsClientsWithAnAddressAndAsksStudentsToCallTheOthers()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);
        var sender = new CapturingEmailSender();

        var result = await new SessionService(db, emailSender: sender)
            .CancelSessionAsync(seed.Session.Id, "Coach malade", default);

        Assert.Equal(CancelSessionStatus.Cancelled, result.Status);
        var email = Assert.Single(sender.Messages);
        Assert.Equal("alice@mail.com", email.Recipient);
        Assert.Contains("Séance annulée", email.Subject);
        Assert.Contains("Bonjour Alice", email.TextBody);
        Assert.Contains("Coach malade", email.TextBody);

        var callNotice = Assert.Single(db.Notifications, n => n.RecipientId == seed.Student.Id
            && n.Message.StartsWith("À appeler"));
        Assert.Contains("Bernard Sansmail", callNotice.Message);
        Assert.Contains("0470 12 34 56", callNotice.Message);
        Assert.Contains("Coach malade", callNotice.Message);
        Assert.DoesNotContain(db.Notifications, n => n.Message.Contains("Alice"));
        Assert.DoesNotContain(db.Notifications, n => n.RecipientId == seed.Admin.Id
            && n.Message.StartsWith("À appeler"));
    }

    [Fact]
    public async Task AnInactiveStudentIsNotAskedToCall()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);
        seed.Student.IsActive = false;
        await db.SaveChangesAsync();

        await new SessionService(db, emailSender: new CapturingEmailSender())
            .CancelSessionAsync(seed.Session.Id, "Coach malade", default);

        Assert.DoesNotContain(db.Notifications, n => n.Message.StartsWith("À appeler"));
    }

    [Fact]
    public async Task NoEmailIsSentWhenTheSessionIsAlreadyCancelled()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);
        seed.Session.Status = SessionStatus.Cancelled;
        await db.SaveChangesAsync();
        var sender = new CapturingEmailSender();

        var result = await new SessionService(db, emailSender: sender)
            .CancelSessionAsync(seed.Session.Id, "Coach malade", default);

        Assert.Equal(CancelSessionStatus.SessionAlreadyCancelled, result.Status);
        Assert.Empty(sender.Messages);
    }

    [Fact]
    public async Task AFailingEmailDoesNotUndoTheCancellation()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);

        var result = await new SessionService(db, emailSender: new FailingEmailSender())
            .CancelSessionAsync(seed.Session.Id, "Coach malade", default);

        Assert.Equal(CancelSessionStatus.Cancelled, result.Status);
        Assert.Equal(SessionStatus.Cancelled, seed.Session.Status);
        Assert.All(db.Reservations, r => Assert.Equal(ReservationStatus.Cancelled, r.Status));
    }

    [Fact]
    public async Task RemovingAClientFromASessionEmailsThem()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);
        var sender = new CapturingEmailSender();

        var result = await new SessionService(db, emailSender: sender)
            .RemoveClientFromSessionAsync(seed.Session.Id, seed.WithEmail.Id, default);

        Assert.Equal(RemoveClientFromSessionStatus.Removed, result.Status);
        var email = Assert.Single(sender.Messages);
        Assert.Equal("alice@mail.com", email.Recipient);
        Assert.Contains("retirée", email.TextBody);
        Assert.DoesNotContain(db.Notifications, n => n.Message.StartsWith("À appeler"));
    }

    [Fact]
    public async Task RemovingAClientWithoutEmailAsksStudentsToCallThem()
    {
        await using var db = CreateDatabase();
        var seed = await SeedAsync(db);
        var sender = new CapturingEmailSender();

        await new SessionService(db, emailSender: sender)
            .RemoveClientFromSessionAsync(seed.Session.Id, seed.WithoutEmail.Id, default);

        Assert.Empty(sender.Messages);
        var callNotice = Assert.Single(db.Notifications, n => n.RecipientId == seed.Student.Id
            && n.Message.StartsWith("À appeler"));
        Assert.Contains("retirée", callNotice.Message);
    }

    private sealed record Seed(Session Session, User WithEmail, User WithoutEmail, User Student, User Admin);

    private static async Task<Seed> SeedAsync(AppDbContext db)
    {
        var admin = new User { Role = Role.Admin, FirstName = "Valérie", LastName = "Admin", Email = "admin@kineline.be" };
        var student = new User { Role = Role.Student, FirstName = "Selin", LastName = "Student", Email = "selin@kineline.be" };
        var withEmail = new User { Role = Role.Client, FirstName = "Alice", LastName = "Mail", Email = "alice@mail.com" };
        var withoutEmail = new User
        {
            Role = Role.Client,
            FirstName = "Bernard",
            LastName = "Sansmail",
            PhoneNumber = "0470 12 34 56"
        };
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquabike,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 5,
            DurationUnit = DurationUnit.Week
        };
        var session = new Session
        {
            ActivityType = ActivityType.Aquabike,
            StartsAt = TimeZoneInfo.ConvertTimeToUtc(SessionDay.ToDateTime(new TimeOnly(18, 30)), Brussels)
        };
        db.Users.AddRange(admin, student);
        db.SubscriptionPlans.Add(plan);
        db.Sessions.Add(session);

        var startDate = SessionGenerator.TodayInBrussels().AddDays(-7);
        foreach (var client in new[] { withEmail, withoutEmail })
        {
            var subscription = new Subscription
            {
                Client = client,
                Plan = plan,
                SessionsUsed = 1,
                Status = SubscriptionStatus.Active,
                PaymentMethod = PaymentMethod.Online,
                StartDate = startDate,
                EndDate = SubscriptionPeriod.ComputeEndDate(plan, startDate)
            };
            db.Reservations.Add(new Reservation { Client = client, Session = session, Subscription = subscription });
        }

        await db.SaveChangesAsync();
        return new Seed(session, withEmail, withoutEmail, student, admin);
    }

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FailingEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("SMTP indisponible");
    }
}