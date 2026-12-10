using backend.Contracts.Account;
using backend.Contracts.Auth;
using backend.Contracts.Clients;
using backend.Data;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace backend.Tests;

public sealed class AccountServiceTests
{
    [Theory]
    [InlineData(null, "+32 470 12 34 56")]
    [InlineData("  ", "+32 470 12 34 56")]
    [InlineData("marie@example.com", null)]
    public async Task StaffCanCreateClientWithEitherContactMethod(string? email, string? phone)
    {
        await using var db = CreateDatabase();
        var result = await CreateService(db).CreateClientProfileAsync(
            new CreateClientProfileRequest("Marie", "Durand", email, phone, null, null), default);

        Assert.Null(result.Errors);
        var client = Assert.Single(await db.Users.ToListAsync());
        Assert.Equal(phone, client.PhoneNumber);
        Assert.Equal(string.IsNullOrWhiteSpace(email) ? null : email, client.Email);
        Assert.Equal(client.Email, result.Client!.Email);
    }

    [Theory]
    [InlineData(null, null, "phoneNumber")]
    [InlineData("  ", "  ", "phoneNumber")]
    [InlineData(null, "invalid", "phoneNumber")]
    [InlineData("invalid", "+32 470 12 34 56", "email")]
    public async Task StaffCannotCreateClientWithMissingOrInvalidContact(
        string? email, string? phone, string errorField)
    {
        await using var db = CreateDatabase();
        var result = await CreateService(db).CreateClientProfileAsync(
            new CreateClientProfileRequest("Marie", "Durand", email, phone, null, null), default);

        Assert.Contains(errorField, result.Errors!.Keys);
        Assert.Empty(db.Users);
    }

    [Fact]
    public async Task UpdateClientChangesInformationButKeepsEmailAndRole()
    {
        await using var db = CreateDatabase();
        var user = await SeedUser(db, Role.Client, "client@example.com");

        var result = await CreateService(db).UpdateClientAsync(
            user.Id,
            new UpdateClientRequest(" Marie ", "Durand", "+32 470 12 34 56", null, ""),
            CancellationToken.None);

        Assert.Null(result.Errors);
        Assert.Equal("Marie", result.Client!.FirstName);
        Assert.Equal("+32 470 12 34 56", result.Client.PhoneNumber);
        Assert.Null(result.Client.Address);
        Assert.Equal("client@example.com", user.Email);
        Assert.Equal(Role.Client, user.Role);
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.Student)]
    public async Task UpdateClientIgnoresStaffAccounts(Role role)
    {
        await using var db = CreateDatabase();
        var user = await SeedUser(db, role, "staff@example.com");

        var result = await CreateService(db).UpdateClientAsync(
            user.Id,
            new UpdateClientRequest("Marie", "Durand", null, null, null),
            CancellationToken.None);

        Assert.Null(result.Client);
        Assert.Null(result.Errors);
        Assert.Equal("Camille", user.FirstName);
    }

    [Fact]
    public async Task UpdateClientWithoutEmailCannotLosePhoneNumber()
    {
        await using var db = CreateDatabase();
        var user = await SeedUser(db, Role.Client, email: null);

        var result = await CreateService(db).UpdateClientAsync(
            user.Id,
            new UpdateClientRequest("Marie", "Durand", "", null, null),
            CancellationToken.None);

        Assert.Contains("phoneNumber", result.Errors!.Keys);
        Assert.Equal("0470123456", user.PhoneNumber);
    }

    [Fact]
    public async Task AnonymizeClientPreservesIdentityAndSubscriptionsButRemovesPersonalData()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, "client@example.com");
        client.PasswordHash = "password-hash";
        client.Address = "Rue Exemple 1";
        client.BirthDate = new DateOnly(1990, 5, 12);
        var plan = new SubscriptionPlan
        {
            Name = "Pack",
            ActivityType = ActivityType.Aquagym,
            Price = 100,
            SessionCount = 10,
            ValidityDuration = 10,
            DurationUnit = DurationUnit.Week
        };
        var subscription = new Subscription
        {
            ClientId = client.Id,
            Client = client,
            Plan = plan,
            PricePaid = 80,
            PaymentMethod = PaymentMethod.Cash,
            Status = SubscriptionStatus.Active,
            SessionsUsed = 4,
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2027, 2, 1)
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Anonymized, result.Status);
        Assert.Equal("Client", client.FirstName);
        Assert.Equal("Anonymisé", client.LastName);
        Assert.Null(client.Email);
        Assert.Null(client.PhoneNumber);
        Assert.Null(client.BirthDate);
        Assert.Null(client.Address);
        Assert.Null(client.PasswordHash);
        Assert.False(client.IsActive);
        Assert.True(client.IsAnonymized);
        Assert.Equal(Role.Client, client.Role);
        Assert.Equal(80, subscription.PricePaid);
        Assert.Equal(PaymentMethod.Cash, subscription.PaymentMethod);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(4, subscription.SessionsUsed);
        Assert.Equal(new DateOnly(2026, 12, 1), subscription.StartDate);
        Assert.Equal(new DateOnly(2027, 2, 1), subscription.EndDate);
        Assert.Empty(await CreateService(db).SearchClientsAsync("Client", CancellationToken.None));
        Assert.Null(await CreateService(db).GetClientDetailsAsync(client.Id, CancellationToken.None));
        Assert.Null(await CreateService(db).AuthenticateClientAsync(
            new LoginRequest("client@example.com", "password"), CancellationToken.None));

        var repeated = await CreateService(db).AnonymizeClientAsync(client.Id, CancellationToken.None);
        Assert.Equal(ClientAnonymizationStatus.AlreadyAnonymized, repeated.Status);
    }

    [Fact]
    public async Task AnonymizationCancelsUpcomingReservationsWithoutRefund()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, "client@example.com");
        var plan = new SubscriptionPlan
        {
            Name = "1 séance",
            ActivityType = ActivityType.Aquagym,
            Price = 15,
            SessionCount = 1,
            ValidityDuration = 0,
            DurationUnit = DurationUnit.Week
        };
        var subscription = new Subscription
        {
            ClientId = client.Id,
            Client = client,
            Plan = plan,
            PricePaid = 15,
            PaymentMethod = PaymentMethod.Online,
            Status = SubscriptionStatus.Active,
            SessionsUsed = 1
        };
        var upcoming = new Session
        {
            ActivityType = ActivityType.Aquagym,
            StartsAt = DateTime.UtcNow.AddDays(1),
            Status = SessionStatus.Scheduled
        };
        var past = new Session
        {
            ActivityType = ActivityType.Aquagym,
            StartsAt = DateTime.UtcNow.AddDays(-1),
            Status = SessionStatus.Scheduled
        };
        db.Subscriptions.Add(subscription);
        db.Sessions.AddRange(upcoming, past);
        await db.SaveChangesAsync();
        var upcomingReservation = new Reservation
        {
            ClientId = client.Id,
            Client = client,
            SessionId = upcoming.Id,
            Session = upcoming,
            SubscriptionId = subscription.Id,
            Status = ReservationStatus.Confirmed
        };
        var pastReservation = new Reservation
        {
            ClientId = client.Id,
            Client = client,
            SessionId = past.Id,
            Session = past,
            SubscriptionId = subscription.Id,
            Status = ReservationStatus.Present
        };
        db.Reservations.AddRange(upcomingReservation, pastReservation);
        await db.SaveChangesAsync();
        var emails = new CapturingEmailSender();

        var result = await new AccountService(db, new PasswordHasher<User>(), emails)
            .AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Anonymized, result.Status);
        Assert.True(client.IsAnonymized);
        Assert.Equal(ReservationStatus.Cancelled, upcomingReservation.Status);
        Assert.Equal(ReservationStatus.Present, pastReservation.Status);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(1, subscription.SessionsUsed);
        Assert.Contains("Vos réservations à venir ont été annulées.", Assert.Single(emails.Messages).TextBody);
    }

    [Fact]
    public async Task AnonymizationIsBlockedByJustificatifs()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, "client@example.com");
        var session = new Session
        {
            ActivityType = ActivityType.Aquagym,
            StartsAt = DateTime.UtcNow.AddDays(-1),
            Status = SessionStatus.Scheduled
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        var reservation = new Reservation
        {
            ClientId = client.Id,
            Client = client,
            SessionId = session.Id,
            Session = session,
            SubscriptionId = 1
        };
        db.Reservations.Add(reservation);
        db.Justificatifs.Add(new Justificatif
        {
            ClientId = client.Id,
            SessionId = session.Id,
            Reservation = reservation,
            Comment = "Commentaire à vérifier"
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Blocked, result.Status);
        Assert.Contains(result.Blockers!, blocker => blocker.Code == "justificatifs" && blocker.Count == 1);
        Assert.False(client.IsAnonymized);
    }

    [Fact]
    public async Task AnonymizationRemovesIdentifyingNotificationsAndKeepsTheOthers()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, "client@example.com");
        var staff = await SeedUser(db, Role.Admin, "admin@example.com");
        db.Notifications.AddRange(
            new Notification { RecipientId = staff.Id, Recipient = staff, Message = "Camille Dupont a annulé sa réservation." },
            new Notification { RecipientId = client.Id, Recipient = client, Message = "Bonjour Camille Dupont, votre séance est confirmée." },
            new Notification { RecipientId = staff.Id, Recipient = staff, Message = "La séance de lundi est complète." });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Anonymized, result.Status);
        Assert.True(client.IsAnonymized);
        var remaining = Assert.Single(await db.Notifications.ToListAsync());
        Assert.Equal("La séance de lundi est complète.", remaining.Message);
    }

    [Fact]
    public async Task AnonymizationSendsAConfirmationEmailToTheFormerAddress()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, "client@example.com");
        var emails = new CapturingEmailSender();

        var result = await new AccountService(db, new PasswordHasher<User>(), emails)
            .AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Anonymized, result.Status);
        var email = Assert.Single(emails.Messages);
        Assert.Equal("client@example.com", email.Recipient);
        Assert.Contains("Camille", email.TextBody);
        Assert.Contains("supprimé", email.TextBody);
        Assert.Null(client.Email);
    }

    [Fact]
    public async Task AnonymizationWithoutEmailSendsNothing()
    {
        await using var db = CreateDatabase();
        var client = await SeedUser(db, Role.Client, null);
        client.PhoneNumber = "0470123456";
        await db.SaveChangesAsync();
        var emails = new CapturingEmailSender();

        var result = await new AccountService(db, new PasswordHasher<User>(), emails)
            .AnonymizeClientAsync(client.Id, CancellationToken.None);

        Assert.Equal(ClientAnonymizationStatus.Anonymized, result.Status);
        Assert.Empty(emails.Messages);
    }

    [Fact]
    public async Task UpdateProfileAllowsChangingOneFieldWhenOthersAreEmpty()
    {
        await using var db = CreateDatabase();
        var user = await SeedAccount(db);

        var result = await CreateService(db).UpdateProfileAsync(
            user.Id,
            new UpdateAccountProfileRequest("Camille", "Dupont", "0499000000", null, ""),
            CancellationToken.None);

        Assert.Null(result.Errors);
        Assert.Equal("0499000000", user.PhoneNumber);
        Assert.Null(user.Address);
        Assert.Null(user.BirthDate);
    }

    [Fact]
    public async Task UpdateProfileCannotEraseSavedAddressOrBirthDate()
    {
        await using var db = CreateDatabase();
        var user = await SeedAccount(db);
        user.Address = "Rue de la Loi 1";
        user.BirthDate = new DateOnly(1990, 5, 12);
        await db.SaveChangesAsync();

        var result = await CreateService(db).UpdateProfileAsync(
            user.Id,
            new UpdateAccountProfileRequest("Camille", "Dupont", null, null, ""),
            CancellationToken.None);

        Assert.Contains("address", result.Errors!.Keys);
        Assert.Contains("birthDate", result.Errors.Keys);
        Assert.Equal("Rue de la Loi 1", user.Address);
    }

    [Theory]
    [InlineData(Role.Admin, "admin.kineline.be")]
    [InlineData(Role.Student, "student.kineline.be")]
    public async Task CreateStaffAccountHashesTemporaryPasswordAndRequiresReplacement(
        Role role, string emailDomain)
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);

        var result = await service.CreateStaffAccountAsync(
            new CreateStaffAccountRequest(
                " Marie ", " Durand ", $" MARIE.DURAND@{emailDomain} ", role),
            CancellationToken.None);

        var created = result.Account!;
        var user = await db.Users.SingleAsync();
        Assert.Equal($"marie.durand@{emailDomain}", created.Account.Email);
        Assert.Equal(role, created.Account.Role);
        Assert.True(created.Account.IsActive);
        Assert.True(created.Account.MustChangePassword);
        Assert.True(created.TemporaryPassword.Length >= 8);
        Assert.NotEqual(created.TemporaryPassword, user.PasswordHash);
        Assert.NotEqual(PasswordVerificationResult.Failed,
            new PasswordHasher<User>().VerifyHashedPassword(user, user.PasswordHash!, created.TemporaryPassword));
        Assert.Single(await service.GetStaffAccountsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CreateStaffAccountAcceptsNormalizedNameAndNumericDuplicateSuffix()
    {
        await using var db = CreateDatabase();
        var result = await CreateService(db).CreateStaffAccountAsync(
            new CreateStaffAccountRequest(
                "Élodie", "Van Der Velde", "elodie.van-der-velde2@student.kineline.be", Role.Student),
            CancellationToken.None);

        Assert.Null(result.Errors);
        Assert.Equal("elodie.van-der-velde2@student.kineline.be", result.Account!.Account.Email);
    }

    [Theory]
    [InlineData(Role.Admin, "marie.durand@student.kineline.be")]
    [InlineData(Role.Student, "marie.dupont@student.kineline.be")]
    [InlineData(Role.Student, "marie.durand@example.com")]
    public async Task CreateStaffAccountRejectsEmailThatDoesNotMatchTheNameAndRole(
        Role role, string email)
    {
        await using var db = CreateDatabase();
        var result = await CreateService(db).CreateStaffAccountAsync(
            new CreateStaffAccountRequest("Marie", "Durand", email, role),
            CancellationToken.None);

        Assert.Contains("email", result.Errors!.Keys);
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task CreateStaffAccountRejectsClientRoleAndDuplicateEmail()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);

        var invalidRole = await service.CreateStaffAccountAsync(
            new CreateStaffAccountRequest("Marie", "Durand", "marie@example.com", Role.Client),
            CancellationToken.None);
        Assert.Contains("role", invalidRole.Errors!.Keys);

        await SeedUser(db, Role.Client, "marie.durand@student.kineline.be");
        var duplicate = await service.CreateStaffAccountAsync(
            new CreateStaffAccountRequest(
                "Marie", "Durand", "marie.durand@student.kineline.be", Role.Student),
            CancellationToken.None);
        Assert.True(duplicate.EmailAlreadyExists);
    }

    [Fact]
    public async Task StaffAccountCanBeDeactivatedAndReactivatedButSelfAndLastAdminAreProtected()
    {
        await using var db = CreateDatabase();
        var requester = await SeedUser(db, Role.Admin, "admin@example.com");
        var otherAdmin = await SeedUser(db, Role.Admin, "other-admin@example.com");
        var student = await SeedUser(db, Role.Student, "student@example.com");
        var service = CreateService(db);

        var self = await service.UpdateStaffAccountStatusAsync(
            requester.Id, requester.Id, false, CancellationToken.None);
        Assert.Equal(StaffAccountStatusUpdateStatus.CannotDeactivateSelf, self.Status);

        var disabledAdmin = await service.UpdateStaffAccountStatusAsync(
            otherAdmin.Id, requester.Id, false, CancellationToken.None);
        Assert.Equal(StaffAccountStatusUpdateStatus.Updated, disabledAdmin.Status);
        Assert.False(otherAdmin.IsActive);

        var lastAdmin = await service.UpdateStaffAccountStatusAsync(
            requester.Id, student.Id, false, CancellationToken.None);
        Assert.Equal(StaffAccountStatusUpdateStatus.CannotDeactivateLastAdmin, lastAdmin.Status);
        Assert.True(requester.IsActive);

        var reactivated = await service.UpdateStaffAccountStatusAsync(
            otherAdmin.Id, requester.Id, true, CancellationToken.None);
        Assert.Equal(StaffAccountStatusUpdateStatus.Updated, reactivated.Status);
        Assert.True(otherAdmin.IsActive);

        var hasher = new PasswordHasher<User>();
        student.PasswordHash = hasher.HashPassword(student, "student-password");
        await db.SaveChangesAsync();
        Assert.NotNull(await service.AuthenticateClientAsync(
            new LoginRequest(student.Email!, "student-password"), CancellationToken.None));

        var disabledStudent = await service.UpdateStaffAccountStatusAsync(
            student.Id, requester.Id, false, CancellationToken.None);
        Assert.Equal(StaffAccountStatusUpdateStatus.Updated, disabledStudent.Status);
        Assert.Null(await service.AuthenticateClientAsync(
            new LoginRequest(student.Email!, "student-password"), CancellationToken.None));
    }

    [Fact]
    public async Task TemporaryPasswordMustBeChangedBeforeNormalAuthenticationCanContinue()
    {
        await using var db = CreateDatabase();
        var service = CreateService(db);
        var created = (await service.CreateStaffAccountAsync(
            new CreateStaffAccountRequest(
                "Marie", "Durand", "marie.durand@student.kineline.be", Role.Student),
            CancellationToken.None)).Account!;
        var user = await db.Users.SingleAsync();

        var samePassword = await service.ChangeTemporaryPasswordAsync(
            user.Id, created.TemporaryPassword, CancellationToken.None);
        Assert.Contains("newPassword", samePassword.Errors!.Keys);

        var changed = await service.ChangeTemporaryPasswordAsync(
            user.Id, "new-secure-password", CancellationToken.None);
        Assert.False(changed.User!.MustChangePassword);
        Assert.Equal(PasswordVerificationResult.Failed,
            new PasswordHasher<User>().VerifyHashedPassword(
                user, user.PasswordHash!, created.TemporaryPassword));
        Assert.NotNull(await service.AuthenticateClientAsync(
            new LoginRequest(user.Email!, "new-secure-password"), CancellationToken.None));
    }

    private static async Task<User> SeedAccount(AppDbContext db)
    {
        var user = await SeedUser(db, Role.Client, "client@example.com");
        user.PasswordHash = "hash"; // only accounts with a password have a profile
        await db.SaveChangesAsync();
        return user;
    }

    private static AccountService CreateService(AppDbContext db) =>
        new(db, new PasswordHasher<User>());

    private static AppDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<User> SeedUser(AppDbContext db, Role role, string? email)
    {
        var user = new User
        {
            Role = role,
            FirstName = "Camille",
            LastName = "Dupont",
            Email = email,
            PhoneNumber = "0470123456"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }
}