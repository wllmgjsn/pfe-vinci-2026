using System.Security.Claims;
using backend.Contracts.Account;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/account/profile", GetProfile)
            .RequireAuthorization()
            .WithName("GetAccountProfile")
            .WithTags("Account");

        endpoints.MapPut("/api/account/profile", UpdateProfile)
            .RequireAuthorization()
            .WithName("UpdateAccountProfile")
            .WithTags("Account");

        var staffAccounts = endpoints.MapGroup("/api/staff-accounts")
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithTags("Staff accounts");

        staffAccounts.MapGet("/", GetStaffAccounts)
            .WithName("GetStaffAccounts");

        staffAccounts.MapPost("/", CreateStaffAccount)
            .WithName("CreateStaffAccount");

        staffAccounts.MapPut("/{id:int}/status", UpdateStaffAccountStatus)
            .WithName("UpdateStaffAccountStatus");

        return endpoints;
    }

    private static async Task<IResult> GetStaffAccounts(
        IAccountService accountService, HttpContext context, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await accountService.GetStaffAccountsAsync(cancellationToken));
    }

    private static async Task<IResult> CreateStaffAccount(
        CreateStaffAccountRequest request,
        IAccountService accountService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var result = await accountService.CreateStaffAccountAsync(request, cancellationToken);
        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        if (result.EmailAlreadyExists)
        {
            return Results.Conflict(new { error = "Cette adresse e-mail est déjà utilisée." });
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Created("/api/staff-accounts", result.Account);
    }

    private static async Task<IResult> UpdateStaffAccountStatus(
        int id,
        UpdateStaffAccountStatusRequest request,
        IAccountService accountService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var requesterId))
        {
            return Results.Unauthorized();
        }

        var result = await accountService.UpdateStaffAccountStatusAsync(
            id, requesterId, request.IsActive, cancellationToken);

        return result.Status switch
        {
            StaffAccountStatusUpdateStatus.Updated => Results.NoContent(),
            StaffAccountStatusUpdateStatus.NotFound => Results.NotFound(),
            StaffAccountStatusUpdateStatus.CannotDeactivateSelf =>
                Results.Conflict(new { error = "Vous ne pouvez pas désactiver votre propre compte." }),
            StaffAccountStatusUpdateStatus.CannotDeactivateLastAdmin =>
                Results.Conflict(new { error = "Le dernier compte Admin actif ne peut pas être désactivé." }),
            StaffAccountStatusUpdateStatus.ConcurrentUpdate =>
                Results.Conflict(new { error = "L’état des comptes a changé simultanément. Réessayez." }),
            _ => throw new InvalidOperationException($"Résultat de mise à jour inattendu : {result.Status}.")
        };
    }

    private static async Task<IResult> GetProfile(
        IAccountService accountService, HttpContext context, CancellationToken cancellationToken)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return Results.Unauthorized();
        }

        var user = await accountService.GetClientAsync(id, cancellationToken);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        return Profile(context, user);
    }

    private static async Task<IResult> UpdateProfile(
        UpdateAccountProfileRequest request, IAccountService accountService, HttpContext context,
        CancellationToken cancellationToken)
    {
        // The id comes from the cookie, never from the request: users can only edit themselves.
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return Results.Unauthorized();
        }

        var result = await accountService.UpdateProfileAsync(id, request, cancellationToken);

        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        return result.User is null ? Results.Unauthorized() : Profile(context, result.User);
    }

    private static IResult Profile(HttpContext context, User user)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new AccountProfileResponse(
            user.FirstName,
            user.LastName,
            user.Email!,
            user.PhoneNumber,
            user.BirthDate,
            user.Address,
            user.CreatedAt));
    }
}
