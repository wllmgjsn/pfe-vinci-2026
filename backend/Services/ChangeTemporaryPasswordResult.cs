using backend.Models;

namespace backend.Services;

public sealed record ChangeTemporaryPasswordResult(
    User? User = null,
    Dictionary<string, string[]>? Errors = null,
    bool NotRequired = false);
