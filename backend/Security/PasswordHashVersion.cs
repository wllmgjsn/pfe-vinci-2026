using System.Security.Cryptography;
using System.Text;

namespace backend.Security;

public static class PasswordHashVersion
{
    public const string ClaimType = "kineline:password-hash-version";

    public static string Create(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));

    public static bool Matches(string? version, string? passwordHash)
    {
        if (version is null || version.Length != 64 || passwordHash is null)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(version),
            Encoding.ASCII.GetBytes(Create(passwordHash)));
    }
}
