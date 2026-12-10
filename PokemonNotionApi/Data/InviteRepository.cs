using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MySqlConnector;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public sealed partial class InviteRepository(Database db, UserDataProtector protector, IUserRepository users) : IInviteRepository
{
    public const string HashPurpose = "invite";

    [GeneratedRegex("^[A-Za-z0-9_-]{32}$")]
    public static partial Regex CodePattern();

    public async Task<string?> CreateAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var count = new MySqlCommand("""
            SELECT COUNT(*) FROM invites WHERE created_by = @user AND used_by IS NULL AND expires_at > @now;
            """, connection))
        {
            count.Parameters.AddWithValue("@user", userId.ToString());
            count.Parameters.AddWithValue("@now", DateTime.UtcNow);
            if (Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken)) >= IInviteRepository.MaxPendingPerUser)
                return null;
        }

        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24)); // 32 caracteres, 192 bits
        await using var insert = new MySqlCommand("""
            INSERT INTO invites (id, code_hash, created_by, created_at, expires_at)
            VALUES (@id, @hash, @user, @now, @expires);
            """, connection);
        var now = DateTime.UtcNow;
        insert.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        insert.Parameters.AddWithValue("@hash", protector.BlindIndex(HashPurpose, code));
        insert.Parameters.AddWithValue("@user", userId.ToString());
        insert.Parameters.AddWithValue("@now", now);
        insert.Parameters.AddWithValue("@expires", now + IInviteRepository.Lifetime);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return code;
    }

    public async Task<IReadOnlyList<Invite>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = new List<(Guid Id, DateTime Created, DateTime Expires, DateTime? Used, Guid? UsedBy)>();
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand("""
            SELECT id, created_at, expires_at, used_at, used_by FROM invites
            WHERE created_by = @user ORDER BY created_at DESC LIMIT 50;
            """, connection))
        {
            command.Parameters.AddWithValue("@user", userId.ToString());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetGuid(0), reader.GetDateTime(1), reader.GetDateTime(2),
                    reader.IsDBNull(3) ? null : reader.GetDateTime(3), reader.IsDBNull(4) ? null : reader.GetGuid(4)));
        }

        var list = new List<Invite>(rows.Count);
        foreach (var r in rows)
            list.Add(new Invite(r.Id, Utc(r.Created), Utc(r.Expires), r.Used is { } u ? Utc(u) : null,
                r.UsedBy is { } by ? await users.GetPublicNameAsync(by, cancellationToken) : null));
        return list;
    }

    public async Task<bool> RevokeAsync(Guid inviteId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            "DELETE FROM invites WHERE id = @id AND created_by = @user AND used_by IS NULL;", connection);
        command.Parameters.AddWithValue("@id", inviteId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<Guid?> GetPendingInviterAsync(string code, CancellationToken cancellationToken)
    {
        if (!CodePattern().IsMatch(code)) return null;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT i.created_by FROM invites i JOIN users u ON u.id = i.created_by
            WHERE i.code_hash = @hash AND i.used_by IS NULL AND i.expires_at > @now AND u.active = 1;
            """, connection);
        command.Parameters.AddWithValue("@hash", protector.BlindIndex(HashPurpose, code));
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        return await command.ExecuteScalarAsync(cancellationToken) is { } value and not DBNull ? Guid.Parse(value.ToString()!) : null;
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
