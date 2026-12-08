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
}
