using backend.Contracts.Auth;
using backend.Services;
using System.Net.Mail;

namespace backend.Endpoints;

public static class PasswordResetEndpoints
{
    public const string RateLimitPolicy = "password-reset";
    private const string RequestMessage =
        "Si un compte correspond à cette adresse, un lien de réinitialisation va être envoyé.";
    private const string InvalidTokenMessage =
        "Ce lien de réinitialisation est invalide ou a expiré. Demandez-en un nouveau.";

    public static IEndpointRouteBuilder MapPasswordResetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var reset = endpoints.MapGroup("/api/auth/password-reset")
            .WithTags("Authentication")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicy);

        reset.MapPost("/request", RequestReset)
            .WithName("RequestPasswordReset");
        reset.MapPost("/confirm", ConfirmReset)
            .WithName("ConfirmPasswordReset");

        return endpoints;
    }

    private static async Task<IResult> RequestReset(
        PasswordResetRequest request,
        IPasswordResetService passwordResetService,
        ILoggerFactory loggerFactory,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            await passwordResetService.RequestAsync(request.Email, cancellationToken);
        }
        catch (SmtpException exception)
        {
            loggerFactory.CreateLogger("PasswordResetEndpoints").LogError(
                "Password reset email delivery failed (SMTP status {StatusCode}).",
                exception.StatusCode);
        }

        return Results.Ok(new { message = RequestMessage });
    }

    private static async Task<IResult> ConfirmReset(
        ConfirmPasswordResetRequest request,
        IPasswordResetService passwordResetService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Password)
            || request.Password.Length < 8
            || request.Password.Length > 256)
        {
            errors["password"] = ["Le mot de passe doit contenir entre 8 et 256 caractères."];
        }

        if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
        {
            errors["confirmPassword"] = ["Les mots de passe ne correspondent pas."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var reset = await passwordResetService.ResetPasswordAsync(
            request.Token,
            request.Password!,
            cancellationToken);
        return reset
            ? Results.NoContent()
            : Results.BadRequest(new { error = InvalidTokenMessage });
    }
}
