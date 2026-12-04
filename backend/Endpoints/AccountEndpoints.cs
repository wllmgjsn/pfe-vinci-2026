using System.Security.Claims;
using backend.Contracts.Account;
using backend.Models;
using backend.Services;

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

        return endpoints;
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
