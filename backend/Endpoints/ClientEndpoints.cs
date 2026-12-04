using backend.Contracts.Clients;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class ClientEndpoints
{
    public static IEndpointRouteBuilder MapClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/clients", SearchClients)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("SearchClients")
            .WithTags("Clients");

        endpoints.MapPost("/api/clients", CreateClientProfile)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("CreateClientProfile")
            .WithTags("Clients");

        // Students can read a client's file, only admins can change it.
        endpoints.MapGet("/api/clients/{id:int}", GetClient)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("GetClient")
            .WithTags("Clients");

        endpoints.MapGet("/api/clients/{id:int}/subscriptions", GetClientSubscriptions)
            .RequireAuthorization(new AuthorizeAttribute { Roles = $"{Role.Admin},{Role.Student}" })
            .WithName("GetClientSubscriptions")
            .WithTags("Clients");

        endpoints.MapPut("/api/clients/{id:int}", UpdateClient)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("UpdateClient")
            .WithTags("Clients");

        return endpoints;
    }

    private static async Task<IResult> SearchClients(
        string? query,
        IAccountService accountService,
        CancellationToken cancellationToken)
    {
        var clients = await accountService.SearchClientsAsync(query, cancellationToken);
        return Results.Ok(clients);
    }

    private static async Task<IResult> GetClient(
        int id,
        IAccountService accountService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var client = await accountService.GetClientDetailsAsync(id, cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return client is null ? Results.NotFound() : Results.Ok(client);
    }

    private static async Task<IResult> GetClientSubscriptions(
        int id,
        SubscriptionService subscriptionService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await subscriptionService.GetCurrentAsync(id, cancellationToken));
    }

    private static async Task<IResult> UpdateClient(
        int id,
        UpdateClientRequest request,
        IAccountService accountService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var result = await accountService.UpdateClientAsync(id, request, cancellationToken);

        if (result.Errors is not null)
        {
            return Results.ValidationProblem(result.Errors);
        }

        context.Response.Headers.CacheControl = "no-store";
        return result.Client is null ? Results.NotFound() : Results.Ok(result.Client);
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
