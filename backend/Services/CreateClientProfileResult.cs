using backend.Contracts.Clients;

namespace backend.Services;

public sealed record CreateClientProfileResult(
    ClientProfileResponse? Client = null,
    bool AlreadyExists = false,
    bool EmailBelongsToStaff = false,
    Dictionary<string, string[]>? Errors = null);
