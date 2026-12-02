using backend.Contracts.Auth;

namespace backend.Services;

public sealed record RegisterAccountResult(
    RegisterAccountResponse? Account = null,
    bool EmailAlreadyExists = false,
    Dictionary<string, string[]>? Errors = null);
