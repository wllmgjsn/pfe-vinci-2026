using backend.Contracts.Justificatifs;
using backend.Models;
using backend.Services;
using Microsoft.AspNetCore.Authorization;

namespace backend.Endpoints;

public static class JustificatifEndpoints
{
    public static IEndpointRouteBuilder MapJustificatifEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Admin only: students must not see or decide on justifications.
        var staff = new AuthorizeAttribute { Roles = nameof(Role.Admin) };

        endpoints.MapGet("/api/justificatifs", List)
            .RequireAuthorization(staff)
            .WithName("ListJustificatifs")
            .WithTags("Justificatifs");

        endpoints.MapGet("/api/justificatifs/{clientId:int}/{sessionId:int}/proof", GetProof)
            .RequireAuthorization(staff)
            .WithName("GetJustificatifProof")
            .WithTags("Justificatifs");

        endpoints.MapPost("/api/justificatifs/{clientId:int}/{sessionId:int}/decision", Decide)
            .RequireAuthorization(staff)
            .WithName("DecideJustificatif")
            .WithTags("Justificatifs");

        return endpoints;
    }

    private static async Task<IResult> List(
        JustificatifService service,
        HttpContext context,
        CancellationToken cancellationToken,
        bool pending = true)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await service.ListAsync(pending, cancellationToken));
    }

    private static async Task<IResult> GetProof(
        int clientId,
        int sessionId,
        JustificatifService service,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var proof = await service.GetProofAsync(clientId, sessionId, cancellationToken);
        if (proof is null)
        {
            return Results.NotFound(new { error = "Aucun fichier disponible." });
        }

        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(proof.Content, proof.ContentType);
    }

    private static async Task<IResult> Decide(
        int clientId,
        int sessionId,
        JustificatifDecisionRequest request,
        JustificatifService service,
        CancellationToken cancellationToken)
    {
        var status = await service.DecideAsync(clientId, sessionId, request.Accepted, cancellationToken);
        return status switch
        {
            JustificatifDecisionStatus.Decided => Results.NoContent(),
            JustificatifDecisionStatus.NotFound => Results.NotFound(new { error = "Justificatif introuvable." }),
            JustificatifDecisionStatus.AlreadyDecided =>
                Results.Conflict(new { error = "Ce justificatif a déjà fait l’objet d’une décision." }),
            JustificatifDecisionStatus.ReservationNotLate =>
                Results.Conflict(new { error = "Cette réservation n’est plus en attente de décision." }),
            _ => throw new InvalidOperationException("Unknown justificatif decision status.")
        };
    }
}
