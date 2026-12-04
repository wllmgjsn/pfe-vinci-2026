using System.Security.Claims;
using backend.Contracts.Account;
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
