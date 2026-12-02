using System.ComponentModel.DataAnnotations;
using backend.Contracts.Auth;
using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.Services;

public sealed class AccountService(
    AppDbContext db,
    IPasswordHasher<User> passwordHasher) : IAccountService
{
    public async Task<RegisterAccountResult> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken)
    {
        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var email = request.Email?.Trim().ToLowerInvariant();
        var address = request.Address?.Trim();
        var password = request.Password;

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");
        AddRequiredAndLengthError(errors, "address", address, 255, "L’adresse");

        if (string.IsNullOrWhiteSpace(email)
            || !new EmailAddressAttribute().IsValid(email))
        {
            errors["email"] = ["Une adresse e-mail valide est obligatoire."];
        }
        else if (email.Length > 255)
        {
            errors["email"] = ["L’adresse e-mail ne peut pas dépasser 255 caractères."];
        }

        if (request.BirthDate is null
            || request.BirthDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors["birthDate"] = ["Une date de naissance valide est obligatoire."];
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            errors["password"] = ["Le mot de passe doit contenir au moins 8 caractères."];
        }

        if (errors.Count > 0)
        {
            return new RegisterAccountResult(Errors: errors);
        }

        var emailExists = await db.Users.AnyAsync(
            user => user.Email != null && user.Email.ToLower() == email,
            cancellationToken);
        if (emailExists)
        {
            return new RegisterAccountResult(EmailAlreadyExists: true);
        }

        var user = new User
        {
            Role = Role.Client,
            FirstName = firstName!,
            LastName = lastName!,
            Email = email,
            BirthDate = request.BirthDate,
            Address = address,
            PasswordHash = ""
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password!);
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            return new RegisterAccountResult(EmailAlreadyExists: true);
        }

        var response = new RegisterAccountResponse(user.Id, user.Email!, "Client");
        return new RegisterAccountResult(Account: response);
    }

    public async Task<User?> AuthenticateClientAsync(
        LoginRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || email.Length > 255 || string.IsNullOrEmpty(request.Password))
        {
            return null;
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            user => user.Role == Role.Client && user.Email != null && user.Email.ToLower() == email
                && user.PasswordHash != null,
            cancellationToken);

        return user is not null
            && passwordHasher.VerifyHashedPassword(user, user.PasswordHash!, request.Password)
                != PasswordVerificationResult.Failed
            ? user
            : null;
    }

    public Task<User?> GetClientAsync(int id, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(
            user => user.Id == id && user.Role == Role.Client && user.Email != null
                && user.PasswordHash != null,
            cancellationToken);

    private static void AddRequiredAndLengthError(
        IDictionary<string, string[]> errors,
        string field,
        string? value,
        int maxLength,
        string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[field] = [$"{label} est obligatoire."];
        }
        else if (value.Length > maxLength)
        {
            errors[field] = [$"{label} ne peut pas dépasser {maxLength} caractères."];
        }
    }
}
