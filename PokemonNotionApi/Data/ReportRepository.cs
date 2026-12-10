using MySqlConnector;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public sealed class ReportRepository(
    Database db, UserDataProtector protector, IUserRepository users, IMessageRepository messages) : IReportRepository
{
    private const string DetailsField = "report";

    public async Task<ReportResult> ReportMessageAsync(
        Guid reporterId, long messageId, string reason, string? details, CancellationToken cancellationToken)
    {
        var sender = await messages.GetSenderForRecipientAsync(messageId, reporterId, cancellationToken);
        if (sender is null) return ReportResult.NotFound;
        return await InsertAsync(reporterId, sender.Value, "message", messageId, null, null, reason, details, cancellationToken);
    }

    public async Task<ReportResult> ReportBinderAsync(
        Guid reporterId, string kind, string slug, string reason, string? details, CancellationToken cancellationToken)
    {
        var sql = kind switch
        {
            BinderKind.Set => "SELECT user_id FROM binders WHERE slug = @slug AND is_public = 1",
            BinderKind.Custom => "SELECT user_id FROM custom_binders WHERE slug = @slug AND is_public = 1",
            _ => null
        };
        if (sql is null) return ReportResult.NotFound;
        Guid owner;
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand(sql, connection))
        {
            command.Parameters.AddWithValue("@slug", slug);
            if (await command.ExecuteScalarAsync(cancellationToken) is not { } v || v is DBNull) return ReportResult.NotFound;
            owner = Guid.Parse(v.ToString()!);
        }
        if (owner == reporterId) return ReportResult.Self;
        return await InsertAsync(reporterId, owner, "binder", null, kind, slug, reason, details, cancellationToken);
    }

    private async Task<ReportResult> InsertAsync(
        Guid reporterId, Guid reportedId, string targetKind, long? messageId, string? binderKind, string? binderSlug,
        string reason, string? details, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var dup = new MySqlCommand("""
            SELECT COUNT(*) FROM reports WHERE reporter_id = @reporter AND status = 'aberta' AND target_kind = @kind
              AND (message_id <=> @message) AND (binder_kind <=> @bkind) AND (binder_slug <=> @bslug);
            """, connection))
        {
            dup.Parameters.AddWithValue("@reporter", reporterId.ToString());
            dup.Parameters.AddWithValue("@kind", targetKind);
            dup.Parameters.AddWithValue("@message", (object?)messageId ?? DBNull.Value);
            dup.Parameters.AddWithValue("@bkind", (object?)binderKind ?? DBNull.Value);
            dup.Parameters.AddWithValue("@bslug", (object?)binderSlug ?? DBNull.Value);
            if (Convert.ToInt32(await dup.ExecuteScalarAsync(cancellationToken)) > 0) return ReportResult.AlreadyReported;
        }

        await using var insert = new MySqlCommand("""
            INSERT INTO reports (reporter_id, reported_user_id, target_kind, message_id, binder_kind, binder_slug,
                                 reason, details_enc, status, created_at)
            VALUES (@reporter, @reported, @kind, @message, @bkind, @bslug, @reason, @details, 'aberta', @now);
            """, connection);
        insert.Parameters.AddWithValue("@reporter", reporterId.ToString());
        insert.Parameters.AddWithValue("@reported", reportedId.ToString());
        insert.Parameters.AddWithValue("@kind", targetKind);
        insert.Parameters.AddWithValue("@message", (object?)messageId ?? DBNull.Value);
        insert.Parameters.AddWithValue("@bkind", (object?)binderKind ?? DBNull.Value);
        insert.Parameters.AddWithValue("@bslug", (object?)binderSlug ?? DBNull.Value);
        insert.Parameters.AddWithValue("@reason", reason);
        insert.Parameters.AddWithValue("@details",
            string.IsNullOrWhiteSpace(details) ? DBNull.Value : protector.Encrypt(details, reportedId, DetailsField));
        insert.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return ReportResult.Created;
    }

    public async Task<IReadOnlyList<ReportView>> ListAsync(bool onlyOpen, CancellationToken cancellationToken)
    {
        var rows = new List<(long Id, DateTime At, string Status, string? Resolution, Guid? Reporter, Guid Reported,
            bool Active, int Count, string Kind, string Reason, byte[]? Details, Guid? Conv, byte[]? Body, DateTime? MsgAt,
            string? BKind, string? BSlug)>();
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand($"""
            SELECT r.id, r.created_at, r.status, r.resolution, r.reporter_id, r.reported_user_id, u.active,
                   (SELECT COUNT(*) FROM reports x WHERE x.reported_user_id = r.reported_user_id),
                   r.target_kind, r.reason, r.details_enc, m.conversation_id, m.body_enc, m.created_at,
                   r.binder_kind, r.binder_slug
            FROM reports r
            JOIN users u ON u.id = r.reported_user_id
            LEFT JOIN messages m ON m.id = r.message_id
            {(onlyOpen ? "WHERE r.status = 'aberta'" : "")}
            ORDER BY r.status = 'aberta' DESC, r.created_at DESC
            LIMIT 200;
            """, connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetInt64(0), reader.GetDateTime(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetGuid(4),
                    reader.GetGuid(5), Convert.ToBoolean(reader.GetValue(6)), Convert.ToInt32(reader.GetValue(7)),
                    reader.GetString(8), reader.GetString(9), reader.IsDBNull(10) ? null : (byte[])reader[10],
                    reader.IsDBNull(11) ? null : reader.GetGuid(11), reader.IsDBNull(12) ? null : (byte[])reader[12],
                    reader.IsDBNull(13) ? null : reader.GetDateTime(13),
                    reader.IsDBNull(14) ? null : reader.GetString(14), reader.IsDBNull(15) ? null : reader.GetString(15)));
        }

        var list = new List<ReportView>(rows.Count);
        foreach (var r in rows)
            list.Add(new ReportView(r.Id, Utc(r.At), r.Status, r.Resolution,
                r.Reporter is { } rep ? await users.GetPublicNameAsync(rep, cancellationToken) ?? "?" : "Conta excluída",
                r.Reported, await users.GetPublicNameAsync(r.Reported, cancellationToken) ?? "?", r.Active, r.Count,
                r.Kind, r.Reason, r.Details is null ? null : protector.Decrypt(r.Details, r.Reported, DetailsField),
                r.Body is not null && r.Conv is { } c ? protector.Decrypt(r.Body, c, MessageRepository.BodyField) : null,
                r.MsgAt is { } m ? Utc(m) : null,
                r.BKind is { } k && r.BSlug is { } s ? BinderKind.PathPrefix(k) + s : null));
        return list;
    }

    public async Task<int> OpenCountAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("SELECT COUNT(*) FROM reports WHERE status = 'aberta';", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<Guid?> GetOpenReportedUserAsync(long reportId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var find = new MySqlCommand(
            "SELECT reported_user_id FROM reports WHERE id = @id AND status = 'aberta';", connection);
        find.Parameters.AddWithValue("@id", reportId);
        return await find.ExecuteScalarAsync(cancellationToken) is { } v and not DBNull ? Guid.Parse(v.ToString()!) : null;
    }

    public async Task<Guid?> ResolveAsync(long reportId, Guid adminId, string resolution, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var update = new MySqlCommand("""
            UPDATE reports SET status = @status, resolution = @resolution, resolved_by = @admin, resolved_at = @now
            WHERE id = @id AND status = 'aberta';
            """, connection))
        {
            update.Parameters.AddWithValue("@id", reportId);
            update.Parameters.AddWithValue("@status", resolution == "descartada" ? "descartada" : "resolvida");
            update.Parameters.AddWithValue("@resolution", resolution);
            update.Parameters.AddWithValue("@admin", adminId.ToString());
            update.Parameters.AddWithValue("@now", DateTime.UtcNow);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        await using var find = new MySqlCommand("SELECT reported_user_id FROM reports WHERE id = @id;", connection);
        find.Parameters.AddWithValue("@id", reportId);
        return await find.ExecuteScalarAsync(cancellationToken) is { } v and not DBNull ? Guid.Parse(v.ToString()!) : null;
    }

    public async Task ResolveAllForUserAsync(Guid reportedUserId, Guid adminId, string resolution, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var update = new MySqlCommand("""
            UPDATE reports SET status = 'resolvida', resolution = @resolution, resolved_by = @admin, resolved_at = @now
            WHERE reported_user_id = @user AND status = 'aberta';
            """, connection);
        update.Parameters.AddWithValue("@user", reportedUserId.ToString());
        update.Parameters.AddWithValue("@resolution", resolution);
        update.Parameters.AddWithValue("@admin", adminId.ToString());
        update.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await update.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
