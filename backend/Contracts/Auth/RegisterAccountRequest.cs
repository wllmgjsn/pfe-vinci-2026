namespace backend.Contracts.Auth;

public sealed record RegisterAccountRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address,
    string? Password);
