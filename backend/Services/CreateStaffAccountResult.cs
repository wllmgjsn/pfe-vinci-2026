using backend.Contracts.Account;

namespace backend.Services;

public sealed record CreateStaffAccountResult(
    CreatedStaffAccountResponse? Account = null,
    bool EmailAlreadyExists = false,
    Dictionary<string, string[]>? Errors = null);
