using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using backend.Contracts.Account;
using backend.Contracts.Auth;
using backend.Contracts.Clients;
using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.Services;

public sealed class AccountService(
    AppDbContext db,
    IPasswordHasher<User> passwordHasher,
    IEmailSender? emailSender = null,
    ILogger<AccountService>? logger = null) : IAccountService
{
    public async Task<RegisterAccountResult> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken)
    {
        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var email = request.Email?.Trim().ToLowerInvariant();
        var phoneNumber = request.PhoneNumber?.Trim();
        var address = request.Address?.Trim();
        var password = request.Password;

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");
        AddRequiredAndLengthError(errors, "address", address, 255, "L’adresse");

        AddEmailError(errors, email);
        AddPhoneError(errors, phoneNumber);

        AddBirthDateError(errors, request.BirthDate);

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
            PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber,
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

    public async Task<CreateClientProfileResult> CreateClientProfileAsync(
        CreateClientProfileRequest request,
        CancellationToken cancellationToken)
    {
        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var email = request.Email?.Trim().ToLowerInvariant();
        var phoneNumber = request.PhoneNumber?.Trim();
        var address = request.Address?.Trim();

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");
        if (!string.IsNullOrEmpty(email))
        {
            AddEmailError(errors, email);
        }
        else if (string.IsNullOrEmpty(phoneNumber))
        {
            errors["phoneNumber"] = ["Renseignez une adresse e-mail ou un numéro de téléphone."];
        }
        AddPhoneError(errors, phoneNumber);

        if (address?.Length > 255)
        {
            errors["address"] = ["L’adresse ne peut pas dépasser 255 caractères."];
        }

        if (request.BirthDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors["birthDate"] = ["La date de naissance ne peut pas être dans le futur."];
        }

        if (errors.Count > 0)
        {
            return new CreateClientProfileResult(Errors: errors);
        }

        var existing = string.IsNullOrEmpty(email) ? null : await FindByEmailAsync(email, cancellationToken);
        if (existing is not null)
        {
            return ExistingProfile(existing);
        }

        // No password: the client cannot log in with this profile.
        var user = new User
        {
            Role = Role.Client,
            FirstName = firstName!,
            LastName = lastName!,
            Email = string.IsNullOrEmpty(email) ? null : email,
            PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber,
            BirthDate = request.BirthDate,
            Address = string.IsNullOrEmpty(address) ? null : address
        };
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (!string.IsNullOrEmpty(email) && exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        })
        {
            // Created by someone else between the lookup and the insert.
            db.Entry(user).State = EntityState.Detached;
            var concurrentProfile = await FindByEmailAsync(email, cancellationToken);
            if (concurrentProfile is null)
            {
                throw;
            }

            return ExistingProfile(concurrentProfile);
        }

        return new CreateClientProfileResult(Client: ToProfile(user));
    }

    public async Task<List<ClientSearchResult>> SearchClientsAsync(
        string? query,
        CancellationToken cancellationToken)
    {
        var term = query?.Trim();
        if (string.IsNullOrEmpty(term))
        {
            return [];
        }

        return await db.Users
            .AsNoTracking()
            .Where(user => user.Role == Role.Client && !user.IsAnonymized
                && (EF.Functions.ILike(user.FirstName, $"%{term}%")
                    || EF.Functions.ILike(user.LastName, $"%{term}%")
                    || (user.Email != null && EF.Functions.ILike(user.Email, $"%{term}%"))))
            .OrderBy(user => user.LastName)
            .ThenBy(user => user.FirstName)
            .Take(20)
            .Select(user => new ClientSearchResult(user.Id, user.FirstName, user.LastName, user.Email, user.PhoneNumber))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<StaffAccountResponse>> GetStaffAccountsAsync(
        CancellationToken cancellationToken)
    {
        var users = await db.Users
            .AsNoTracking()
            .Where(user => user.Role == Role.Admin || user.Role == Role.Student)
            .OrderBy(user => user.LastName)
            .ThenBy(user => user.FirstName)
            .ToListAsync(cancellationToken);

        return users.Select(ToStaffAccount).ToList();
    }

    public async Task<CreateStaffAccountResult> CreateStaffAccountAsync(
        CreateStaffAccountRequest request,
        CancellationToken cancellationToken)
    {
        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var email = request.Email?.Trim().ToLowerInvariant();

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");
        AddEmailError(errors, email);
        if (request.Role is not Role.Admin and not Role.Student)
        {
            errors["role"] = ["Le rôle doit être Admin ou Étudiant."];
        }
        if (!string.IsNullOrEmpty(firstName) && NormalizeStaffEmailPart(firstName).Length == 0)
        {
            errors["firstName"] = ["Le prénom doit contenir au moins une lettre ou un chiffre."];
        }
        if (!string.IsNullOrEmpty(lastName) && NormalizeStaffEmailPart(lastName).Length == 0)
        {
            errors["lastName"] = ["Le nom doit contenir au moins une lettre ou un chiffre."];
        }

        if (errors.Count > 0)
        {
            return new CreateStaffAccountResult(Errors: errors);
        }

        if (!MatchesStaffEmail(email!, firstName!, lastName!, request.Role))
        {
            errors["email"] =
            [
                $"L’adresse doit respecter le format {NormalizeStaffEmailPart(firstName!)}.{NormalizeStaffEmailPart(lastName!)}"
                    + (request.Role == Role.Admin ? "@admin.kineline.be." : "@student.kineline.be.")
                    + " Un numéro peut être ajouté en cas de doublon."
            ];
            return new CreateStaffAccountResult(Errors: errors);
        }

        if (await db.Users.AnyAsync(
                user => user.Email != null && user.Email.ToLower() == email,
                cancellationToken))
        {
            return new CreateStaffAccountResult(EmailAlreadyExists: true);
        }

        var temporaryPassword = GenerateTemporaryPassword();
        var user = new User
        {
            Role = request.Role,
            FirstName = firstName!,
            LastName = lastName!,
            Email = email,
            IsActive = true,
            MustChangePassword = true,
            PasswordHash = ""
        };
        user.PasswordHash = passwordHasher.HashPassword(user, temporaryPassword);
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
            db.Entry(user).State = EntityState.Detached;
            return new CreateStaffAccountResult(EmailAlreadyExists: true);
        }

        return new CreateStaffAccountResult(
            Account: new CreatedStaffAccountResponse(ToStaffAccount(user), temporaryPassword));
    }

    public async Task<StaffAccountStatusUpdateResult> UpdateStaffAccountStatusAsync(
        int id,
        int requesterId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        try
        {
            var user = await db.Users.FirstOrDefaultAsync(
                user => user.Id == id && (user.Role == Role.Admin || user.Role == Role.Student),
                cancellationToken);
            if (user is null)
            {
                return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.NotFound);
            }

            if (user.IsActive == isActive)
            {
                return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.Updated);
            }

            if (!isActive && user.Id == requesterId)
            {
                return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.CannotDeactivateSelf);
            }

            if (!isActive && user.Role == Role.Admin
                && await db.Users.CountAsync(
                    account => account.Role == Role.Admin && account.IsActive,
                    cancellationToken) <= 1)
            {
                return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.CannotDeactivateLastAdmin);
            }

            user.IsActive = isActive;
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.Updated);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.SerializationFailure
        })
        {
            return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.ConcurrentUpdate);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SerializationFailure)
        {
            return new StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus.ConcurrentUpdate);
        }
    }

    public async Task<ChangeTemporaryPasswordResult> ChangeTemporaryPasswordAsync(
        int id,
        string? newPassword,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(
            account => account.Id == id && account.IsActive
                && (account.Role == Role.Admin || account.Role == Role.Student),
            cancellationToken);
        if (user is null)
        {
            return new ChangeTemporaryPasswordResult();
        }

        if (!user.MustChangePassword || user.PasswordHash is null)
        {
            return new ChangeTemporaryPasswordResult(NotRequired: true);
        }

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
        {
            errors["newPassword"] = ["Le mot de passe doit contenir au moins 8 caractères."];
        }
        else if (passwordHasher.VerifyHashedPassword(user, user.PasswordHash, newPassword)
            != PasswordVerificationResult.Failed)
        {
            errors["newPassword"] = ["Le nouveau mot de passe doit être différent du mot de passe temporaire."];
        }

        if (errors.Count > 0)
        {
            return new ChangeTemporaryPasswordResult(Errors: errors);
        }

        user.PasswordHash = passwordHasher.HashPassword(user, newPassword!);
        user.MustChangePassword = false;
        await db.SaveChangesAsync(cancellationToken);
        return new ChangeTemporaryPasswordResult(User: user);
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
            user => user.Email != null && user.Email.ToLower() == email
                && user.PasswordHash != null && user.IsActive,
            cancellationToken);

        return user is not null
            && passwordHasher.VerifyHashedPassword(user, user.PasswordHash!, request.Password)
                != PasswordVerificationResult.Failed
            ? user
            : null;
    }

    public Task<User?> GetClientAsync(int id, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(
                user => user.Id == id && user.Email != null
                && user.PasswordHash != null && user.IsActive,
            cancellationToken);

    public async Task<UpdateProfileResult> UpdateProfileAsync(
        int id,
        UpdateAccountProfileRequest request,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(
            user => user.Id == id && user.Email != null && user.PasswordHash != null
                && user.IsActive && !user.IsAnonymized,
            cancellationToken);
        if (user is null)
        {
            return new UpdateProfileResult();
        }

        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var phoneNumber = request.PhoneNumber?.Trim();
        var address = request.Address?.Trim();

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");

        // Address and birth date may stay empty, but a saved value cannot be erased.
        if (!string.IsNullOrEmpty(address) || user.Address is not null)
        {
            AddRequiredAndLengthError(errors, "address", address, 255, "L’adresse");
        }

        if (request.BirthDate is not null || user.BirthDate is not null)
        {
            AddBirthDateError(errors, request.BirthDate);
        }

        // The phone number is optional: an empty value removes it.
        AddPhoneError(errors, phoneNumber);

        if (errors.Count > 0)
        {
            return new UpdateProfileResult(Errors: errors);
        }

        user.FirstName = firstName!;
        user.LastName = lastName!;
        user.PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber;
        user.BirthDate = request.BirthDate;
        user.Address = string.IsNullOrEmpty(address) ? null : address;
        await db.SaveChangesAsync(cancellationToken);

        return new UpdateProfileResult(User: user);
    }

    public async Task<ClientDetailsResponse?> GetClientDetailsAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            user => user.Id == id && user.Role == Role.Client && !user.IsAnonymized,
            cancellationToken);

        return user is null ? null : ToDetails(user);
    }

    public async Task<UpdateClientResult> UpdateClientAsync(
        int id,
        UpdateClientRequest request,
        CancellationToken cancellationToken)
    {
        // Only clients: staff accounts cannot be edited this way.
        var user = await db.Users.FirstOrDefaultAsync(
            user => user.Id == id && user.Role == Role.Client && !user.IsAnonymized,
            cancellationToken);
        if (user is null)
        {
            return new UpdateClientResult();
        }

        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();
        var phoneNumber = request.PhoneNumber?.Trim();
        var address = request.Address?.Trim();

        var errors = new Dictionary<string, string[]>();
        AddRequiredAndLengthError(errors, "firstName", firstName, 50, "Le prénom");
        AddRequiredAndLengthError(errors, "lastName", lastName, 50, "Le nom");
        AddPhoneError(errors, phoneNumber);

        if (address?.Length > 255)
        {
            errors["address"] = ["L’adresse ne peut pas dépasser 255 caractères."];
        }

        if (request.BirthDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors["birthDate"] = ["La date de naissance ne peut pas être dans le futur."];
        }

        // A user must stay reachable (CK_User_Contact).
        if (user.Email is null && string.IsNullOrEmpty(phoneNumber))
        {
            errors["phoneNumber"] = ["Un numéro de téléphone est obligatoire pour un client sans e-mail."];
        }

        if (errors.Count > 0)
        {
            return new UpdateClientResult(Errors: errors);
        }

        user.FirstName = firstName!;
        user.LastName = lastName!;
        user.PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber;
        user.BirthDate = request.BirthDate;
        user.Address = string.IsNullOrEmpty(address) ? null : address;
        await db.SaveChangesAsync(cancellationToken);

        return new UpdateClientResult(Client: ToDetails(user));
    }

    public async Task<ClientAnonymizationResult> AnonymizeClientAsync(
        int id,
        CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        var user = db.Database.IsRelational()
            ? await db.Users
                .FromSqlInterpolated($"SELECT * FROM \"Users\" WHERE \"Id\" = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
            : await db.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

        if (user is null || user.Role != Role.Client)
        {
            return new ClientAnonymizationResult(ClientAnonymizationStatus.NotFound);
        }

        if (user.IsAnonymized)
        {
            return new ClientAnonymizationResult(ClientAnonymizationStatus.AlreadyAnonymized);
        }

        var justificatifs = await db.Justificatifs.CountAsync(
            justificatif => justificatif.ClientId == id,
            cancellationToken);

        var blockers = new List<ClientAnonymizationBlocker>();
        if (justificatifs > 0)
        {
            blockers.Add(new ClientAnonymizationBlocker("justificatifs", justificatifs));
        }
        if (blockers.Count > 0)
        {
            return new ClientAnonymizationResult(ClientAnonymizationStatus.Blocked, blockers);
        }

        // Upcoming reservations are cancelled to free the places. Nothing is refunded or credited back:
        // a client who wants a refund cancels the session before asking for the deletion.
        var now = DateTime.UtcNow;
        var upcomingReservations = await db.Reservations
            .Where(reservation => reservation.ClientId == id
                && reservation.Status == ReservationStatus.Confirmed
                && reservation.Session.Status == SessionStatus.Scheduled
                && reservation.Session.StartsAt > now)
            .ToListAsync(cancellationToken);
        foreach (var reservation in upcomingReservations)
        {
            reservation.Status = ReservationStatus.Cancelled;
        }

        // Notifications naming the client are removed with the account: the staff cannot edit them.
        db.Notifications.RemoveRange(await FindIdentifyingNotificationsAsync(user, cancellationToken));

        // Kept to confirm the deletion once the identifiers are erased.
        var confirmation = string.IsNullOrWhiteSpace(user.Email)
            ? null
            : BuildDeletionEmail(user, upcomingReservations.Count > 0);

        user.FirstName = "Client";
        user.LastName = "Anonymisé";
        user.Email = null;
        user.PhoneNumber = null;
        user.PasswordHash = null;
        user.IsActive = false;
        user.IsAnonymized = true;
        user.MustChangePassword = false;
        user.BirthDate = null;
        user.Address = null;

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        if (confirmation is not null)
        {
            await SendDeletionEmailAsync(confirmation);
        }

        return new ClientAnonymizationResult(ClientAnonymizationStatus.Anonymized);
    }

    private static EmailMessage BuildDeletionEmail(User user, bool reservationsCancelled)
    {
        var greeting = $"Bonjour {user.FirstName},";
        var message = "Votre compte Kineline a été supprimé et vos données personnelles ont été effacées."
            + (reservationsCancelled ? " Vos réservations à venir ont été annulées." : "");
        const string closing = "Si vous pensez qu’il s’agit d’une erreur, contactez le centre.";
        const string signature = "L’équipe Kineline";
        return new EmailMessage(
            user.Email!,
            "Suppression de votre compte Kineline",
            $"{greeting}\n\n{message}\n\n{closing}\n\n{signature}",
            $"<p>{WebUtility.HtmlEncode(greeting)}</p>"
                + $"<p>{WebUtility.HtmlEncode(message)}</p>"
                + $"<p>{WebUtility.HtmlEncode(closing)}</p>"
                + $"<p>{WebUtility.HtmlEncode(signature)}</p>");
    }

    // Sent after the commit: a sending failure is logged and does not undo the deletion.
    private async Task SendDeletionEmailAsync(EmailMessage email)
    {
        if (emailSender is null)
        {
            return;
        }

        try
        {
            await emailSender.SendAsync(email, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger?.LogError(exception, "Could not send the account deletion email to {Recipient}.", email.Recipient);
        }
    }

    private async Task<List<Notification>> FindIdentifyingNotificationsAsync(
        User user,
        CancellationToken cancellationToken)
    {
        var staffIds = await db.Users
            .Where(account => account.Role == Role.Admin || account.Role == Role.Student)
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        var notifications = await db.Notifications
            .Where(notification => notification.RecipientId == user.Id
                || staffIds.Contains(notification.RecipientId))
            .ToListAsync(cancellationToken);

        return notifications
            .Where(notification => ContainsClientIdentifier(notification.Message, user))
            .ToList();
    }

    private static bool ContainsClientIdentifier(string message, User user)
    {
        var fullName = $"{user.FirstName} {user.LastName}";
        if (fullName.Length >= 5
            && message.Contains(fullName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(user.Email)
            && message.Contains(user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var phoneDigits = user.PhoneNumber is null
            ? ""
            : new string(user.PhoneNumber.Where(char.IsDigit).ToArray());
        if (phoneDigits.Length >= 7)
        {
            var messageDigits = new string(message.Where(char.IsDigit).ToArray());
            if (messageDigits.Contains(phoneDigits, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(
            user => user.Email != null && user.Email.ToLower() == email,
            cancellationToken);

    private static CreateClientProfileResult ExistingProfile(User user) =>
        user.Role == Role.Client
            ? new CreateClientProfileResult(Client: ToProfile(user), AlreadyExists: true)
            : new CreateClientProfileResult(EmailBelongsToStaff: true);

    private static ClientProfileResponse ToProfile(User user) =>
        new(user.Id, user.FirstName, user.LastName, user.Email);

    private static ClientDetailsResponse ToDetails(User user) =>
        new(user.Id, user.FirstName, user.LastName, user.Email,
            user.PhoneNumber, user.BirthDate, user.Address, user.CreatedAt);

    private static StaffAccountResponse ToStaffAccount(User user) =>
        new(user.Id, user.FirstName, user.LastName, user.Email!, user.Role,
            user.IsActive, user.MustChangePassword, user.CreatedAt);

    private static string GenerateTemporaryPassword() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(18))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static void AddPhoneError(IDictionary<string, string[]> errors, string? phoneNumber)
    {
        if (!string.IsNullOrEmpty(phoneNumber)
            && (phoneNumber.Length > 20 || !new PhoneAttribute().IsValid(phoneNumber)))
        {
            errors["phoneNumber"] = ["Le numéro de téléphone n’est pas valide (20 caractères maximum)."];
        }
    }

    private static void AddEmailError(IDictionary<string, string[]> errors, string? email)
    {
        if (string.IsNullOrWhiteSpace(email)
            || !new EmailAddressAttribute().IsValid(email))
        {
            errors["email"] = ["Une adresse e-mail valide est obligatoire."];
        }
        else if (email.Length > 255)
        {
            errors["email"] = ["L’adresse e-mail ne peut pas dépasser 255 caractères."];
        }
    }

    private static void AddBirthDateError(IDictionary<string, string[]> errors, DateOnly? birthDate)
    {
        if (birthDate is null || birthDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors["birthDate"] = ["Une date de naissance valide est obligatoire."];
        }
    }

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

    private static bool MatchesStaffEmail(string email, string firstName, string lastName, Role role)
    {
        var domain = role == Role.Admin ? "@admin.kineline.be" : "@student.kineline.be";
        var expectedPrefix = $"{NormalizeStaffEmailPart(firstName)}.{NormalizeStaffEmailPart(lastName)}";
        var localPart = email[..email.LastIndexOf('@')];
        return localPart.StartsWith(expectedPrefix, StringComparison.Ordinal)
            && (localPart.Length == expectedPrefix.Length
                || IsValidDuplicateSuffix(localPart.AsSpan(expectedPrefix.Length)))
            && email.EndsWith(domain, StringComparison.Ordinal);
    }

    private static bool IsValidDuplicateSuffix(ReadOnlySpan<char> suffix)
    {
        if (suffix.Length == 0
            || suffix[0] is < '1' or > '9'
            || (suffix.Length == 1 && suffix[0] == '1'))
        {
            return false;
        }

        for (var index = 1; index < suffix.Length; index++)
        {
            if (suffix[index] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeStaffEmailPart(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD).ToLowerInvariant();
        var result = new StringBuilder(normalized.Length);

        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                result.Append(character);
            }
            else if (result.Length > 0 && result[^1] != '-')
            {
                result.Append('-');
            }
        }

        return result.ToString().Trim('-');
    }
}