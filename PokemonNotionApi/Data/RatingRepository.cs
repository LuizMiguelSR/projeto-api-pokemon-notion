using MySqlConnector;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public sealed class RatingRepository(Database db) : IRatingRepository
{
    // Média bayesiana: começa como se cada fichário tivesse 2 votos de nota 3.
    // Um único 5 vale 3,67; dez votos 5 valem 4,67. Evita que um voto só domine o ranking.
    private const int PriorVotes = 2;
    private const int PriorMean = 3;

    public async Task<RatingSummary> GetSummaryAsync(
        string kind, string slug, Guid? viewerId, Guid ownerId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT COALESCE(AVG(stars), 0), COUNT(*),
                   MAX(CASE WHEN user_id = @viewer THEN stars END)
            FROM binder_ratings WHERE binder_kind = @kind AND binder_slug = @slug;
            """, connection);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@viewer", viewerId?.ToString() ?? "");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new RatingSummary(
            Convert.ToDouble(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)),
            reader.IsDBNull(2) ? null : Convert.ToInt32(reader.GetValue(2)),
            viewerId is not null && viewerId != ownerId);
    }

    public async Task<RateResult> RateAsync(string kind, string slug, Guid userId, int stars, CancellationToken cancellationToken)
    {
        if (stars is < 1 or > 5) return RateResult.NotFound;
        var ownerSql = kind switch
        {
            BinderKind.Set => "SELECT b.user_id FROM binders b JOIN users u ON u.id = b.user_id WHERE b.slug = @slug AND b.is_public = 1 AND u.active = 1",
            BinderKind.Custom => "SELECT b.user_id FROM custom_binders b JOIN users u ON u.id = b.user_id WHERE b.slug = @slug AND b.is_public = 1 AND u.active = 1",
            _ => null
        };
        if (ownerSql is null) return RateResult.NotFound;

        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var owner = new MySqlCommand(ownerSql, connection))
        {
            owner.Parameters.AddWithValue("@slug", slug);
            var value = await owner.ExecuteScalarAsync(cancellationToken);
            if (value is null or DBNull) return RateResult.NotFound;
            if (Guid.Parse(value.ToString()!) == userId) return RateResult.OwnBinder;
        }

        await using var upsert = new MySqlCommand("""
            INSERT INTO binder_ratings (binder_kind, binder_slug, user_id, stars, rated_at)
            VALUES (@kind, @slug, @user, @stars, @now)
            ON DUPLICATE KEY UPDATE stars = VALUES(stars), rated_at = VALUES(rated_at);
            """, connection);
        upsert.Parameters.AddWithValue("@kind", kind);
        upsert.Parameters.AddWithValue("@slug", slug);
        upsert.Parameters.AddWithValue("@user", userId.ToString());
        upsert.Parameters.AddWithValue("@stars", stars);
        upsert.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await upsert.ExecuteNonQueryAsync(cancellationToken);
        return RateResult.Saved;
    }

    public async Task<IReadOnlyList<RankedBinder>> GetTopAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"""
            SELECT x.kind, x.slug, x.title, x.subtitle, x.image, x.owner, COALESCE(r.avg_stars, 0), COALESCE(r.votes, 0), x.views,
                   (COALESCE(r.total, 0) + {PriorVotes * PriorMean}) / (COALESCE(r.votes, 0) + {PriorVotes}) AS score
            FROM (
                SELECT 'set' AS kind, b.slug, s.name AS title, s.series AS subtitle, s.logo_url AS image,
                       b.user_id AS owner, b.views
                FROM binders b
                JOIN card_sets s ON s.id = b.set_id
                JOIN users u ON u.id = b.user_id
                WHERE b.is_public = 1 AND u.active = 1
                UNION ALL
                SELECT 'custom', b.slug, b.name, NULL,
                       (SELECT SUBSTRING_INDEX(GROUP_CONCAT(c.image_small ORDER BY x.position SEPARATOR ' '), ' ', 3)
                          FROM custom_binder_cards x JOIN cards c ON c.id = x.card_id WHERE x.binder_id = b.id),
                       b.user_id, b.views
                FROM custom_binders b
                JOIN users u ON u.id = b.user_id
                WHERE b.is_public = 1 AND u.active = 1
            ) x
            LEFT JOIN (
                SELECT binder_kind, binder_slug, AVG(stars) AS avg_stars, SUM(stars) AS total, COUNT(*) AS votes
                FROM binder_ratings GROUP BY binder_kind, binder_slug
            ) r ON r.binder_kind = x.kind AND r.binder_slug = x.slug
            ORDER BY (r.votes IS NULL), score DESC, votes DESC, x.views DESC
            LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 24));
        var list = new List<RankedBinder>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new RankedBinder(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetGuid(5), Convert.ToDouble(reader.GetValue(6)), Convert.ToInt32(reader.GetValue(7)),
                reader.GetInt32(8)));
        return list;
    }

    public async Task DeleteForBinderAsync(string kind, string slug, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            "DELETE FROM binder_ratings WHERE binder_kind = @kind AND binder_slug = @slug;", connection);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@slug", slug);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
