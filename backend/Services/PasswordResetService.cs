using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Encodings.Web;
using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace backend.Services;

public sealed class PasswordResetService : IPasswordResetService
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IEmailSender _emailSender;
    private readonly IDataProtector _protector;
    private readonly PasswordResetOptions _options;
    private readonly TimeProvider _timeProvider;

    public PasswordResetService(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher,
        IEmailSender emailSender,
        IDataProtectionProvider dataProtectionProvider,
        IOptions<PasswordResetOptions> options,
        TimeProvider timeProvider)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _emailSender = emailSender;
        _protector = dataProtectionProvider.CreateProtector("Kineline.PasswordReset.v1");
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public async Task RequestAsync(string? email, CancellationToken cancellationToken)
    {
        var normalizedEmail = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedEmail)
            || normalizedEmail.Length > 255
            || !new EmailAddressAttribute().IsValid(normalizedEmail))
        {
            return;
        }

        var user = await _db.Users.SingleOrDefaultAsync(
            candidate => candidate.Email != null
                && candidate.Email.ToLower() == normalizedEmail
                && candidate.PasswordHash != null,
            cancellationToken);
        if (user?.PasswordHash is not { Length: > 0 } passwordHash)
        {
            return;
        }

        var payload = new PasswordResetTokenPayload(
            user.Id,
            passwordHash,
            _timeProvider.GetUtcNow().Add(TokenLifetime));
        var token = _protector.Protect(JsonSerializer.Serialize(payload));
        var resetUrl = BuildResetUrl(token);
        var encodedUrl = HtmlEncoder.Default.Encode(resetUrl);

        await _emailSender.SendAsync(
            new EmailMessage(
                user.Email!,
                "Réinitialiser votre mot de passe Kineline",
                $"Pour choisir un nouveau mot de passe, ouvrez ce lien :\n{resetUrl}\n\n"
                    + "Ce lien expire dans 30 minutes. Si vous n'êtes pas à l'origine de cette demande, ignorez cet e-mail.",
                $"<p>Pour choisir un nouveau mot de passe, utilisez ce lien :</p>"
                    + $"<p><a href=\"{encodedUrl}\">Réinitialiser mon mot de passe</a></p>"
                    + "<p>Ce lien expire dans 30 minutes. Si vous n'êtes pas à l'origine de cette demande, ignorez cet e-mail.</p>"),
            cancellationToken);
    }

    public async Task<bool> ResetPasswordAsync(
        string? token,
        string password,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            return false;
        }

        PasswordResetTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PasswordResetTokenPayload>(_protector.Unprotect(token));
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null
            || payload.UserId <= 0
            || string.IsNullOrEmpty(payload.PasswordHash)
            || payload.ExpiresAtUtc <= _timeProvider.GetUtcNow())
        {
            return false;
        }

        var user = await _db.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == payload.UserId && candidate.PasswordHash != null,
            cancellationToken);
        if (user?.PasswordHash is not { Length: > 0 } currentHash
            || !string.Equals(currentHash, payload.PasswordHash, StringComparison.Ordinal))
        {
            return false;
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, password);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.Entry(user).State = EntityState.Detached;
            return false;
        }
    }

    private string BuildResetUrl(string token)
    {
        var baseUrl = new Uri(_options.FrontendBaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        var resetPage = new Uri(baseUrl, "reinitialiser-mot-de-passe");
        var url = new UriBuilder(resetPage)
        {
            Fragment = $"token={Uri.EscapeDataString(token)}"
        };
        return url.Uri.ToString();
    }

    private sealed record PasswordResetTokenPayload(
        int UserId,
        string PasswordHash,
        DateTimeOffset ExpiresAtUtc);
}
