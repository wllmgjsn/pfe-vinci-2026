using backend.Contracts.Clients;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class ClientEndpoints
{
    public static IEndpointRouteBuilder MapClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/clients", CreateClientProfile)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("CreateClientProfile")
            .WithTags("Clients");

        return endpoints;
    }

    private static async Task<IResult> CreateClientProfile(
        CreateClientProfileRequest request,
        IAccountService accountService,
        CancellationToken cancellationToken)
    {
        var result = await accountService.CreateClientProfileAsync(request, cancellationToken);

        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        if (result.EmailBelongsToStaff)
        {
            return Results.Conflict(new { error = "Cette adresse e-mail appartient à un membre de l’équipe." });
        }

        // UC23: an email already used by a client returns that profile instead of a duplicate.
        return result.AlreadyExists
            ? Results.Ok(result.Client)
            : Results.Created($"/api/clients/{result.Client!.Id}", result.Client);
    }
}
