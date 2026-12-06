using backend.Contracts.Clients;

namespace backend.Services;

// Both properties null = no client found for this id.
public sealed record UpdateClientResult(
    ClientDetailsResponse? Client = null,
    Dictionary<string, string[]>? Errors = null);
