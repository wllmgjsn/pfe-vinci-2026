using backend.Contracts.Auth;

namespace backend.Services;

public interface IAccountService
{
    Task<RegisterAccountResult> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken);
}
