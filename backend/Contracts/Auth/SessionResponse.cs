namespace backend.Contracts.Auth;

public sealed record SessionResponse(
    int Id,
    string FirstName,
    string Role,
    bool MustChangePassword = false);
