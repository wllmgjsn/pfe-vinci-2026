namespace backend.Contracts.Account;

public sealed record AccountProfileResponse(
    string FirstName,
    string LastName,
    string Email,
    string? PhoneNumber,
    DateOnly? BirthDate,
    string? Address,
    DateTime CreatedAt);
