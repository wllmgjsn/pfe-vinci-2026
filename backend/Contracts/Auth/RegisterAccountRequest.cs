namespace backend.Contracts.Auth;

public sealed record RegisterAccountRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    DateOnly? BirthDate,
    string? Address,
    string? Password);
