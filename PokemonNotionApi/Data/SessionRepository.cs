using MySqlConnector;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

/// <summary>Sessões de login guardadas no servidor: o cookie só carrega o id, e revogar aqui derruba o acesso.</summary>
public sealed class SessionRepository(Database db) : ISessionRepository
{
    private const string ActiveFilter = "revoked_at IS NULL AND expires_at > @now AND last_seen_at > @idle";

    public async Task<Guid> CreateAsync(Guid userId, string device, string ipPrefix, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var insert = new MySqlCommand("""
            INSERT INTO user_sessions (id, user_id, created_at, last_seen_at, expires_at, device, ip_prefix)
            VALUES (@id, @user, @now, @now, @expires, @device, @ip);
            """, connection))
        {
            insert.Parameters.AddWithValue("@id", id.ToString());
            insert.Parameters.AddWithValue("@user", userId.ToString());
            insert.Parameters.AddWithValue("@now", now);
            insert.Parameters.AddWithValue("@expires", now + ISessionRepository.AbsoluteLifetime);
            insert.Parameters.AddWithValue("@device", device.Length > 80 ? device[..80] : device);
            insert.Parameters.AddWithValue("@ip", ipPrefix.Length > 48 ? ipPrefix[..48] : ipPrefix);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        // Passou do limite: revoga as mais antigas. Também limpa sessões mortas há mais de 90 dias.
        await using var trim = new MySqlCommand($"""
            UPDATE user_sessions s
            JOIN (SELECT id FROM user_sessions WHERE user_id = @user AND {ActiveFilter}
                  ORDER BY last_seen_at DESC LIMIT 100000 OFFSET {ISessionRepository.MaxActivePerUser}) old ON old.id = s.id
            SET s.revoked_at = @now;
            DELETE FROM user_sessions WHERE user_id = @user AND (revoked_at < @purge OR expires_at < @purge);
            """, connection);
        trim.Parameters.AddWithValue("@user", userId.ToString());
        trim.Parameters.AddWithValue("@now", now);
        trim.Parameters.AddWithValue("@idle", now - ISessionRepository.IdleTimeout);
        trim.Parameters.AddWithValue("@purge", now.AddDays(-90));
        await trim.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task<Guid?> GetActiveOwnerAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"SELECT user_id FROM user_sessions WHERE id = @id AND {ActiveFilter};", connection);
        command.Parameters.AddWithValue("@id", sessionId.ToString());
        AddTimes(command);
        return await command.ExecuteScalarAsync(cancellationToken) is { } value and not DBNull ? Guid.Parse(value.ToString()!) : null;
    }

    public async Task TouchAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            "UPDATE user_sessions SET last_seen_at = @now WHERE id = @id AND revoked_at IS NULL;", connection);
        command.Parameters.AddWithValue("@id", sessionId.ToString());
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserSession>> ListActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"""
            SELECT id, created_at, last_seen_at, expires_at, device, ip_prefix FROM user_sessions
            WHERE user_id = @user AND {ActiveFilter} ORDER BY last_seen_at DESC;
            """, connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        AddTimes(command);
        var list = new List<UserSession>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new UserSession(reader.GetGuid(0), Utc(reader.GetDateTime(1)), Utc(reader.GetDateTime(2)),
                Utc(reader.GetDateTime(3)), reader.GetString(4), reader.GetString(5)));
        return list;
    }

    public async Task<bool> RevokeAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            UPDATE user_sessions SET revoked_at = @now WHERE id = @id AND user_id = @user AND revoked_at IS NULL;
            """, connection);
        command.Parameters.AddWithValue("@id", sessionId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<Guid>> RevokeAllAsync(Guid userId, Guid? except, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var select = new MySqlCommand(
            "SELECT id FROM user_sessions WHERE user_id = @user AND revoked_at IS NULL AND id <> @except;", connection))
        {
            select.Parameters.AddWithValue("@user", userId.ToString());
            select.Parameters.AddWithValue("@except", except?.ToString() ?? "");
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetGuid(0));
        }
        await using var update = new MySqlCommand(
            "UPDATE user_sessions SET revoked_at = @now WHERE user_id = @user AND revoked_at IS NULL AND id <> @except;", connection);
        update.Parameters.AddWithValue("@user", userId.ToString());
        update.Parameters.AddWithValue("@except", except?.ToString() ?? "");
        update.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await update.ExecuteNonQueryAsync(cancellationToken);
        return ids;
    }

    private static void AddTimes(MySqlCommand command)
    {
        var now = DateTime.UtcNow;
        command.Parameters.AddWithValue("@now", now);
        command.Parameters.AddWithValue("@idle", now - ISessionRepository.IdleTimeout);
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
