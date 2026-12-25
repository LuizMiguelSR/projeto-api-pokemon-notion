using MySqlConnector;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public sealed class UserRepository(Database db, UserDataProtector protector) : IUserRepository
{
    private const string EmailField = "email";
    private const string NameField = "name";

    /// <summary>Cria ou atualiza o usuário a partir do login Google. E-mail e nome são guardados criptografados.</summary>
    public async Task<SignInResult> SignInFromGoogleAsync(
        string googleSubject, string email, string name, bool isAdmin, string? inviteCode, CancellationToken cancellationToken)
    {
        // Dois logins com o mesmo convite podem travar um ao outro; o MySQL desfaz um deles e pede para repetir.
        const int maxAttempts = 4;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await TrySignInAsync(googleSubject, email, name, isAdmin, inviteCode, cancellationToken);
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.LockDeadlock && attempt < maxAttempts)
            {
                await Task.Delay(Random.Shared.Next(20, 80) * attempt, cancellationToken);
            }
        }
    }

    private async Task<SignInResult> TrySignInAsync(
        string googleSubject, string email, string name, bool isAdmin, string? inviteCode, CancellationToken cancellationToken)
    {
        var subHash = protector.BlindIndex("google-sub", googleSubject);
        var emailHash = protector.BlindIndex("email", email);
        name = Truncate(string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name.Trim(), 120);
        email = Truncate(email.Trim(), 320);
        var now = DateTime.UtcNow;

        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid? id = null;
        string role = Roles.User;
        var active = true;
        await using (var find = new MySqlCommand(
            "SELECT id, role, active FROM users WHERE google_sub_hash = @sub FOR UPDATE;", connection, transaction))
        {
            find.Parameters.AddWithValue("@sub", subHash);
            await using var reader = await find.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                id = reader.GetGuid(0);
                role = reader.GetString(1);
                active = Convert.ToBoolean(reader.GetValue(2));
            }
        }

        var isNew = id is null;
        if (isNew && !isAdmin && inviteCode is null)
            return new SignInResult(SignInStatus.InviteRequired);
        if (!active)
            return new SignInResult(SignInStatus.Blocked);

        if (isAdmin) role = Roles.Admin;
        var userId = id ?? Guid.NewGuid();

        await using (var write = connection.CreateCommand())
        {
            write.Transaction = transaction;
            write.CommandText = id is null
                ? """
                  INSERT INTO users (id, google_sub_hash, email_hash, email_enc, name_enc, role, active, created_at, last_login_at)
                  VALUES (@id, @sub, @email_hash, @email_enc, @name_enc, @role, 1, @now, @now);
                  """
                : """
                  UPDATE users SET email_hash = @email_hash, email_enc = @email_enc, name_enc = @name_enc,
                         role = @role, last_login_at = @now
                  WHERE id = @id;
                  """;
            write.Parameters.AddWithValue("@id", userId.ToString());
            write.Parameters.AddWithValue("@sub", subHash);
            write.Parameters.AddWithValue("@email_hash", emailHash);
            write.Parameters.AddWithValue("@email_enc", protector.Encrypt(email, userId, EmailField));
            write.Parameters.AddWithValue("@name_enc", protector.Encrypt(name, userId, NameField));
            write.Parameters.AddWithValue("@role", role);
            write.Parameters.AddWithValue("@now", now);
            await write.ExecuteNonQueryAsync(cancellationToken);
        }

        // Conta nova (que não é admin): gasta o convite. Se outro já usou, venceu ou o autor foi bloqueado, desfaz tudo.
        if (isNew && !isAdmin)
        {
            await using var consume = new MySqlCommand("""
                UPDATE invites i JOIN users u ON u.id = i.created_by
                SET i.used_by = @id, i.used_at = @now
                WHERE i.code_hash = @hash AND i.used_by IS NULL AND i.expires_at > @now AND u.active = 1;
                UPDATE users SET invited_by = (SELECT created_by FROM invites WHERE code_hash = @hash) WHERE id = @id;
                """, connection, transaction);
            consume.Parameters.AddWithValue("@id", userId.ToString());
            consume.Parameters.AddWithValue("@hash", protector.BlindIndex(InviteRepository.HashPurpose, inviteCode!));
            consume.Parameters.AddWithValue("@now", now);
            // Soma das linhas encontradas nos dois UPDATEs: 1 do convite + 1 do usuário.
            if (await consume.ExecuteNonQueryAsync(cancellationToken) < 2)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SignInResult(SignInStatus.InviteInvalid);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new SignInResult(SignInStatus.Ok, new UserAccount(userId, name, email, role, active));
    }

    public async Task<(string Role, bool Active)?> GetAccessAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("SELECT role, active FROM users WHERE id = @id;", connection);
        command.Parameters.AddWithValue("@id", userId.ToString());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? (reader.GetString(0), Convert.ToBoolean(reader.GetValue(1))) : null;
    }

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT u.id, u.email_enc, u.name_enc, u.role, u.active, u.created_at, u.last_login_at,
                   COALESCE((SELECT SUM(qty_normal + qty_foil + qty_reverse) FROM user_cards uc WHERE uc.user_id = u.id), 0),
                   (SELECT COUNT(*) FROM binders b WHERE b.user_id = u.id AND b.is_public = 1)
            FROM users u
            ORDER BY u.created_at;
            """, connection);
        var users = new List<AppUser>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetGuid(0);
            users.Add(new AppUser(
                id,
                protector.Decrypt((byte[])reader[2], id, NameField),
                MaskEmail(protector.Decrypt((byte[])reader[1], id, EmailField)),
                reader.GetString(3),
                Convert.ToInt32(reader.GetValue(7)),
                Convert.ToInt32(reader.GetValue(8)),
                AsUtc(reader.GetDateTime(5)),
                reader.IsDBNull(6) ? null : AsUtc(reader.GetDateTime(6)),
                Convert.ToBoolean(reader.GetValue(4))));
        }
        return users;
    }

    public async Task<AppUser?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        (await ListAsync(cancellationToken)).FirstOrDefault(u => u.Id == userId);

    public async Task<string?> GetPublicNameAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("SELECT name_enc FROM users WHERE id = @id;", connection);
        command.Parameters.AddWithValue("@id", userId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is byte[] enc
            ? PublicName(protector.Decrypt(enc, userId, NameField))
            : null;
    }

    public async Task SetActiveAsync(Guid userId, bool active, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("UPDATE users SET active = @active WHERE id = @id;", connection);
        command.Parameters.AddWithValue("@id", userId.ToString());
        command.Parameters.AddWithValue("@active", active);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> GetEmailAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("SELECT email_enc FROM users WHERE id = @id;", connection);
        command.Parameters.AddWithValue("@id", userId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is byte[] enc
            ? protector.Decrypt(enc, userId, EmailField)
            : null;
    }

    public async Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            DELETE r FROM binder_ratings r JOIN binders b ON r.binder_kind = 'set' AND r.binder_slug = b.slug
            WHERE b.user_id = @id;
            DELETE r FROM binder_ratings r JOIN custom_binders b ON r.binder_kind = 'custom' AND r.binder_slug = b.slug
            WHERE b.user_id = @id;
            UPDATE users SET invited_by = NULL WHERE invited_by = @id;
            DELETE FROM users WHERE id = @id;
            """, connection, transaction);
        command.Parameters.AddWithValue("@id", userId.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
        await using var check = new MySqlCommand("SELECT COUNT(*) FROM users WHERE id = @id;", connection, transaction);
        check.Parameters.AddWithValue("@id", userId.ToString());
        var gone = Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken)) == 0;
        await transaction.CommitAsync(cancellationToken);
        return gone;
    }

    /// <summary>"Luiz Miguel Rodrigues" vira "Luiz R." no fichário público.</summary>
    public static string PublicName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "Colecionador",
            1 => parts[0],
            _ => $"{parts[0]} {char.ToUpperInvariant(parts[^1][0])}."
        };
    }

    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "•••";
        return $"{email[..Math.Min(2, at)]}•••{email[at..]}";
    }

    private static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
