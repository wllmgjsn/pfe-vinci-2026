using backend.Models;

namespace backend.Contracts.Account;

public sealed record CreateStaffAccountRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    Role Role);
