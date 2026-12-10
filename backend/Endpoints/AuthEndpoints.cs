using System.Globalization;
using System.Security.Claims;
using backend.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using backend.Contracts.Auth;
using backend.Services;
using backend.Security;

namespace backend.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/register", RegisterAccount)
            .AllowAnonymous()
            .WithName("RegisterAccount")
            .WithTags("Authentication");

        var sessions = endpoints.MapGroup("/api/auth").WithTags("Authentication");
        sessions.MapPost("/login", Login).AllowAnonymous();
        sessions.MapGet("/session", GetSession).RequireAuthorization();
        sessions.MapPost("/logout", (Delegate)Logout).RequireAuthorization();
        sessions.MapPost("/change-temporary-password", ChangeTemporaryPassword).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> Login(
        LoginRequest request, IAccountService accountService, HttpContext context,
        CancellationToken cancellationToken)
    {
        var user = await accountService.AuthenticateClientAsync(request, cancellationToken);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        await context.SignInAsync(CreatePrincipal(user));
        return Session(context, user);
    }

    private static async Task<IResult> ChangeTemporaryPassword(
        ChangeTemporaryPasswordRequest request,
        IAccountService accountService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return Results.Unauthorized();
        }

        var result = await accountService.ChangeTemporaryPasswordAsync(
            id, request.NewPassword, cancellationToken);
        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        if (result.NotRequired)
        {
            return Results.Conflict(new { error = "Le changement de mot de passe temporaire n’est pas requis." });
        }

        if (result.User is null)
        {
            return Results.Unauthorized();
        }

        await context.SignInAsync(CreatePrincipal(result.User));
        return Session(context, result.User);
    }

    private static async Task<IResult> GetSession(
        IAccountService accountService, HttpContext context, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return Results.Unauthorized();
        }

        var user = await accountService.GetClientAsync(id, cancellationToken);
        return user is null ? Results.Unauthorized() : Session(context, user);
    }

    private static async Task<IResult> Logout(HttpContext context)
    {
        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        await context.SignOutAsync();
        return Results.NoContent();
    }

    private static IResult Session(HttpContext context, User user)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new SessionResponse(
            user.Id, user.FirstName, user.Role.ToString(), user.MustChangePassword));
    }

    private static ClaimsPrincipal CreatePrincipal(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(PasswordHashVersion.ClaimType, PasswordHashVersion.Create(user.PasswordHash!))
        };
        if (user.MustChangePassword)
        {
            claims.Add(new Claim(TemporaryPasswordChange.ClaimType, bool.TrueString));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme));
    }

    private static async Task<IResult> RegisterAccount(
        RegisterAccountRequest request,
        IAccountService accountService,
        CancellationToken cancellationToken)
    {
        var result = await accountService.RegisterAsync(request, cancellationToken);

        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        if (result.EmailAlreadyExists)
        {
            return Results.Conflict(new { error = "Cette adresse e-mail est déjà utilisée." });
        }

        return Results.Created(
            $"/api/users/{result.Account!.Id}",
            result.Account);
    }
}
