namespace backend.Contracts.Auth;

public sealed record PasswordResetRequest(string? Email);

public sealed record ConfirmPasswordResetRequest(
    string? Token,
    string? Password,
    string? ConfirmPassword);
