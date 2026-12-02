using backend.Contracts.Auth;
using backend.Services;

namespace backend.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/register", RegisterAccount)
            .WithName("RegisterAccount")
            .WithTags("Authentication");

        return endpoints;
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
