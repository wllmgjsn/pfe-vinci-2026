namespace backend.Services;

public interface IPasswordResetService
{
    Task RequestAsync(string? email, CancellationToken cancellationToken);
    Task<bool> ResetPasswordAsync(string? token, string password, CancellationToken cancellationToken);
}
