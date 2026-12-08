using backend.Models;

namespace backend.Contracts.Account;

public sealed record StaffAccountResponse(
    int Id,
    string FirstName,
    string LastName,
    string Email,
    Role Role,
    bool IsActive,
    bool MustChangePassword,
    DateTime CreatedAt);
