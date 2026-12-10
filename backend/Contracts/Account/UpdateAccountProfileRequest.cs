namespace backend.Contracts.Account;

// Only non-sensitive fields: email, password and role cannot be changed here.
public sealed record UpdateAccountProfileRequest(
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address);
