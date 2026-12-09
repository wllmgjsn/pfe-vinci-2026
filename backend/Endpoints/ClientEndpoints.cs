using backend.Contracts.Clients;
using backend.Contracts.Subscriptions;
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

        endpoints.MapPut("/api/clients/{clientId:int}/subscriptions/{subscriptionId:int}/extend", ExtendClientSubscription)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("ExtendClientSubscription")
            .WithTags("Clients");

        var adminSubscriptions = endpoints.MapGroup("/api/clients/{clientId:int}/subscriptions/{subscriptionId:int}")
            .RequireAuthorization(new AuthorizeAttribute { Roles = nameof(Role.Admin) })
            .WithTags("Clients");

        adminSubscriptions.MapPut("", UpdateClientSubscription).WithName("UpdateClientSubscription");
        adminSubscriptions.MapPost("/remove", RemoveClientSubscription).WithName("RemoveClientSubscription");

        endpoints.MapPut("/api/clients/{id:int}", UpdateClient)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("UpdateClient")
            .WithTags("Clients");

        endpoints.MapDelete("/api/clients/{id:int}", AnonymizeClient)
            .RequireAuthorization(new AuthorizeAttribute { Roles = Role.Admin.ToString() })
            .WithName("AnonymizeClient")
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
        return Results.Ok(await subscriptionService.GetCurrentAsync(
            id, cancellationToken, includePastPacks: context.User.IsInRole(nameof(Role.Admin))));
    }

    private static async Task<IResult> UpdateClientSubscription(
        int clientId, int subscriptionId, UpdateSubscriptionRequest request,
        SubscriptionService subscriptionService, CancellationToken cancellationToken) =>
        ManageResult(await subscriptionService.ManageAsync(
            clientId, subscriptionId, request.Reason, request, cancellationToken));

    private static async Task<IResult> RemoveClientSubscription(
        int clientId, int subscriptionId, RemoveSubscriptionRequest request,
        SubscriptionService subscriptionService, CancellationToken cancellationToken) =>
        ManageResult(await subscriptionService.ManageAsync(
            clientId, subscriptionId, request.Reason, null, cancellationToken));

    private static IResult ManageResult(ManageSubscriptionResult result) => result.Status switch
    {
        ManageSubscriptionStatus.Saved => Results.NoContent(),
        ManageSubscriptionStatus.NotFound => Results.NotFound(),
        ManageSubscriptionStatus.Invalid => Results.BadRequest(new { error = result.Error }),
        _ => Results.Conflict(new { error = result.Error }),
    };

    private static async Task<IResult> ExtendClientSubscription(
        int clientId,
        int subscriptionId,
        ExtendSubscriptionRequest request,
        SubscriptionService subscriptionService,
        CancellationToken cancellationToken)
    {
        var result = await subscriptionService.ExtendAsync(
            clientId, subscriptionId, request, cancellationToken);

        return result.Status switch
        {
            ExtendSubscriptionStatus.NotFound => Results.NotFound(),
            ExtendSubscriptionStatus.NotExtendable => Results.Conflict(new
            {
                error = "Seul un abonnement actif à durée, avec des séances restantes, peut être prolongé."
            }),
            ExtendSubscriptionStatus.InvalidEndDate => Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["newEndDate"] = ["La nouvelle date doit être postérieure à la date de fin actuelle."]
            }),
            ExtendSubscriptionStatus.InvalidReason => Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["reason"] = ["Le motif est obligatoire et ne peut pas dépasser 400 caractères."]
            }),
            ExtendSubscriptionStatus.Extended => Results.Ok(new SubscriptionResponse(
                result.Subscription!.Id,
                result.Subscription.Plan.ActivityType,
                result.Subscription.Plan.Name,
                result.Subscription.Status,
                result.Subscription.StartDate,
                result.Subscription.EndDate,
                result.Subscription.Plan.SessionCount,
                result.Subscription.Plan.SessionCount - result.Subscription.SessionsUsed,
                result.Subscription.Plan.ValidityDuration,
                null,
                ClosureDays: result.Subscription.ClosureDays,
                ActivityBalances: SubscriptionService.ActivityBalances(result.Subscription))),
            _ => throw new InvalidOperationException($"Résultat de prolongation inattendu : {result.Status}.")
        };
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

    private static async Task<IResult> AnonymizeClient(
        int id,
        IAccountService accountService,
        CancellationToken cancellationToken)
    {
        var result = await accountService.AnonymizeClientAsync(id, cancellationToken);

        return result.Status switch
        {
            ClientAnonymizationStatus.Anonymized => Results.NoContent(),
            ClientAnonymizationStatus.NotFound => Results.NotFound(),
            ClientAnonymizationStatus.AlreadyAnonymized =>
                Results.Conflict(new { code = "already_anonymized", error = "Ce client est déjà anonymisé." }),
            ClientAnonymizationStatus.Blocked => Results.Conflict(new
            {
                code = "anonymization_blocked",
                error = "L’anonymisation est bloquée : certaines données nécessitent un traitement préalable.",
                blockers = result.Blockers
            }),
            _ => throw new InvalidOperationException($"Résultat d’anonymisation inattendu : {result.Status}.")
        };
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
