using backend.Contracts.Account;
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
