using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

internal static class ClientAccountAccess
{
    public static async Task<User?> LockActiveClientAsync(
        AppDbContext db,
        int clientId,
        CancellationToken cancellationToken)
    {
        var client = db.Database.IsRelational()
            ? await db.Users
                .FromSqlInterpolated($"SELECT * FROM \"Users\" WHERE \"Id\" = {clientId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
            : await db.Users.SingleOrDefaultAsync(user => user.Id == clientId, cancellationToken);

        return client is { Role: Role.Client, IsActive: true, IsAnonymized: false }
            ? client
            : null;
    }
}
