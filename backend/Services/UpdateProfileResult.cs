using backend.Models;

namespace backend.Services;

// Both properties null = no account found for this id.
public sealed record UpdateProfileResult(
    User? User = null,
    Dictionary<string, string[]>? Errors = null);
