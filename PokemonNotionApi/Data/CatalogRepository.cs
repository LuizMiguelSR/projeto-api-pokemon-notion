using System.Data.Common;
using System.Security.Cryptography;
using MySqlConnector;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public sealed class CatalogRepository(Database db) : ICatalogRepository
{
    private const string CardColumns = """
        c.id, c.set_id, c.number, c.name, c.rarity, c.card_type, c.image_small, c.image_large,
        c.price_normal, c.price_foil, c.price_reverse, c.price_updated_at
        """;

    // ---------- Coleções ----------

    public async Task UpsertSetAsync(CardSet set, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            INSERT INTO card_sets (id, name, series, release_date, printed_total, total, logo_url, symbol_url, imported_at)
            VALUES (@id, @name, @series, @release, @printed, @total, @logo, @symbol, @now)
            ON DUPLICATE KEY UPDATE name = VALUES(name), series = VALUES(series), release_date = VALUES(release_date),
                printed_total = VALUES(printed_total), total = VALUES(total), logo_url = VALUES(logo_url),
                symbol_url = VALUES(symbol_url), imported_at = VALUES(imported_at);
            """, connection);
        command.Parameters.AddWithValue("@id", set.Id);
        command.Parameters.AddWithValue("@name", set.Name);
        command.Parameters.AddWithValue("@series", set.Series);
        command.Parameters.AddWithValue("@release", set.ReleaseDate is { } d ? d.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
        command.Parameters.AddWithValue("@printed", set.PrintedTotal);
        command.Parameters.AddWithValue("@total", set.Total);
        command.Parameters.AddWithValue("@logo", (object?)set.LogoUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@symbol", (object?)set.SymbolUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertCardsAsync(IEnumerable<(Card Card, int SortOrder)> cards, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var (card, sortOrder) in cards)
        {
            await using var command = new MySqlCommand("""
                INSERT INTO cards (id, set_id, number, sort_order, name, rarity, card_type, image_small, image_large)
                VALUES (@id, @set, @number, @sort, @name, @rarity, @type, @small, @large)
                ON DUPLICATE KEY UPDATE number = VALUES(number), sort_order = VALUES(sort_order), name = VALUES(name),
                    rarity = VALUES(rarity), card_type = VALUES(card_type),
                    image_small = VALUES(image_small), image_large = VALUES(image_large);
                """, connection, transaction);
            command.Parameters.AddWithValue("@id", card.Id);
            command.Parameters.AddWithValue("@set", card.SetId);
            command.Parameters.AddWithValue("@number", card.Number);
            command.Parameters.AddWithValue("@sort", sortOrder);
            command.Parameters.AddWithValue("@name", card.Name);
            command.Parameters.AddWithValue("@rarity", (object?)card.Rarity ?? DBNull.Value);
            command.Parameters.AddWithValue("@type", (object?)card.Type ?? DBNull.Value);
            command.Parameters.AddWithValue("@small", (object?)card.ImageUrl ?? DBNull.Value);
            command.Parameters.AddWithValue("@large", (object?)card.ImageUrlLarge ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SetProgress>> GetSetProgressAsync(Guid? userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT s.id, s.name, s.series, s.release_date, s.printed_total, s.total, s.logo_url, s.symbol_url,
                   COUNT(uc.card_id),
                   COALESCE(SUM(uc.qty_normal * COALESCE(c.price_normal, 0)
                       + uc.qty_foil * COALESCE(c.price_foil, c.price_normal, 0)
                       + uc.qty_reverse * COALESCE(c.price_reverse, c.price_normal, 0)), 0)
            FROM card_sets s
            LEFT JOIN cards c ON c.set_id = s.id
            LEFT JOIN user_cards uc ON uc.card_id = c.id AND uc.user_id = @user
                 AND (uc.qty_normal + uc.qty_foil + uc.qty_reverse) > 0
            GROUP BY s.id, s.name, s.series, s.release_date, s.printed_total, s.total, s.logo_url, s.symbol_url
            ORDER BY s.release_date DESC;
            """, connection);
        command.Parameters.AddWithValue("@user", userId?.ToString() ?? string.Empty);
        var list = new List<SetProgress>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new SetProgress(ReadSet(reader), Convert.ToInt32(reader.GetValue(8)), reader.GetDecimal(9)));
        return list;
    }

    public async Task<CardSet?> GetSetAsync(string setId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT id, name, series, release_date, printed_total, total, logo_url, symbol_url
            FROM card_sets WHERE id = @id;
            """, connection);
        command.Parameters.AddWithValue("@id", setId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadSet(reader) : null;
    }

    // ---------- Cartas do usuário ----------

    public async Task<IReadOnlyList<BinderSlot>> GetBinderAsync(string setId, Guid? userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"""
            SELECT {CardColumns}, uc.qty_normal, uc.qty_foil, uc.qty_reverse
            FROM cards c
            LEFT JOIN user_cards uc ON uc.card_id = c.id AND uc.user_id = @user
            WHERE c.set_id = @set
            ORDER BY c.sort_order, c.number;
            """, connection);
        command.Parameters.AddWithValue("@set", setId);
        command.Parameters.AddWithValue("@user", userId?.ToString() ?? string.Empty);
        var slots = new List<BinderSlot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var card = ReadCard(reader);
            var owned = reader.IsDBNull(12) ? null
                : new OwnedCard(card, reader.GetInt16(12), reader.GetInt16(13), reader.GetInt16(14));
            slots.Add(new BinderSlot(card, owned is { Quantity: > 0 } ? owned : null));
        }
        return slots;
    }

    public async Task<IReadOnlyList<OwnedCard>> GetOwnedCardsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"""
            SELECT {CardColumns}, uc.qty_normal, uc.qty_foil, uc.qty_reverse
            FROM user_cards uc
            JOIN cards c ON c.id = uc.card_id
            WHERE uc.user_id = @user AND (uc.qty_normal + uc.qty_foil + uc.qty_reverse) > 0
            ORDER BY c.set_id, c.sort_order;
            """, connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        var list = new List<OwnedCard>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new OwnedCard(ReadCard(reader), reader.GetInt16(12), reader.GetInt16(13), reader.GetInt16(14)));
        return list;
    }

    public async Task<Card?> GetCardAsync(string cardId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand($"SELECT {CardColumns} FROM cards c WHERE c.id = @id;", connection);
        command.Parameters.AddWithValue("@id", cardId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadCard(reader) : null;
    }

    /// <summary>Várias cartas de uma vez (as que existem no catálogo), por id.</summary>
    public async Task<IReadOnlyDictionary<string, Card>> GetCardsAsync(IReadOnlyCollection<string> cardIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, Card>();
        if (cardIds.Count == 0) return result;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand { Connection = connection };
        var names = new List<string>();
        foreach (var (id, i) in cardIds.Take(200).Select((id, i) => (id, i)))
        {
            names.Add("@id" + i);
            command.Parameters.AddWithValue("@id" + i, id);
        }
        command.CommandText = $"SELECT {CardColumns} FROM cards c WHERE c.id IN ({string.Join(",", names)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var card = ReadCard(reader);
            result[card.Id] = card;
        }
        return result;
    }

    /// <summary>Soma (ou subtrai) uma unidade de uma versão. Quantidade fica entre 0 e 99.</summary>
    public async Task<OwnedCard?> AdjustQuantityAsync(
        Guid userId, string cardId, CardVariant variant, int delta, CancellationToken cancellationToken)
    {
        // Nome de coluna vem de um enum, nunca da requisição.
        var column = variant switch
        {
            CardVariant.Foil => "qty_foil",
            CardVariant.Reverse => "qty_reverse",
            _ => "qty_normal"
        };
        delta = Math.Clamp(delta, -99, 99);

        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand($"""
            INSERT INTO user_cards (user_id, card_id, qty_normal, qty_foil, qty_reverse, updated_at)
            SELECT @user, c.id, 0, 0, 0, @now FROM cards c WHERE c.id = @card
            ON DUPLICATE KEY UPDATE updated_at = VALUES(updated_at);
            UPDATE user_cards SET {column} = LEAST(99, GREATEST(0, {column} + @delta))
            WHERE user_id = @user AND card_id = @card;
            DELETE FROM user_cards WHERE user_id = @user AND card_id = @card
              AND qty_normal + qty_foil + qty_reverse = 0;
            """, connection))
        {
            command.Parameters.AddWithValue("@user", userId.ToString());
            command.Parameters.AddWithValue("@card", cardId);
            command.Parameters.AddWithValue("@delta", delta);
            command.Parameters.AddWithValue("@now", DateTime.UtcNow);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var card = await GetCardAsync(cardId, cancellationToken);
        if (card is null) return null;
        var slot = (await GetBinderAsync(card.SetId, userId, cancellationToken)).First(s => s.Card.Id == cardId);
        return slot.Owned ?? new OwnedCard(card, 0, 0, 0);
    }

    /// <returns>false se a carta não existe.</returns>
    public async Task<bool> SetQuantitiesAsync(
        Guid userId, string cardId, int normal, int foil, int reverse, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var exists = new MySqlCommand("SELECT 1 FROM cards WHERE id = @id;", connection))
        {
            exists.Parameters.AddWithValue("@id", cardId);
            if (await exists.ExecuteScalarAsync(cancellationToken) is null) return false;
        }

        await using var command = connection.CreateCommand();
        if (normal + foil + reverse == 0)
        {
            command.CommandText = "DELETE FROM user_cards WHERE user_id = @user AND card_id = @card;";
        }
        else
        {
            command.CommandText = """
                INSERT INTO user_cards (user_id, card_id, qty_normal, qty_foil, qty_reverse, updated_at)
                VALUES (@user, @card, @n, @f, @r, @now)
                ON DUPLICATE KEY UPDATE qty_normal = VALUES(qty_normal), qty_foil = VALUES(qty_foil),
                    qty_reverse = VALUES(qty_reverse), updated_at = VALUES(updated_at);
                """;
            command.Parameters.AddWithValue("@n", normal);
            command.Parameters.AddWithValue("@f", foil);
            command.Parameters.AddWithValue("@r", reverse);
            command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        }
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@card", cardId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

    // ---------- Compartilhamento ----------

    public async Task<BinderShare?> GetShareAsync(Guid userId, string setId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            "SELECT slug, is_public, views FROM binders WHERE user_id = @user AND set_id = @set;", connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@set", setId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new BinderShare(reader.GetString(0), Convert.ToBoolean(reader.GetValue(1)), reader.GetInt32(2))
            : null;
    }

    public async Task<BinderShare> SetShareAsync(Guid userId, string setId, bool isPublic, CancellationToken cancellationToken)
    {
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand("""
            INSERT INTO binders (user_id, set_id, slug, is_public, views, created_at)
            VALUES (@user, @set, @slug, @public, 0, @now)
            ON DUPLICATE KEY UPDATE is_public = VALUES(is_public);
            """, connection))
        {
            command.Parameters.AddWithValue("@user", userId.ToString());
            command.Parameters.AddWithValue("@set", setId);
            command.Parameters.AddWithValue("@slug", NewSlug(setId));
            command.Parameters.AddWithValue("@public", isPublic);
            command.Parameters.AddWithValue("@now", DateTime.UtcNow);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        return (await GetShareAsync(userId, setId, cancellationToken))!;
    }

    /// <summary>Fichário público pelo slug. Conta a visualização.</summary>
    public async Task<(Guid OwnerId, string SetId, int Views)?> OpenSharedAsync(
        string slug, bool countView, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var bump = new MySqlCommand(
            "UPDATE binders SET views = views + @inc WHERE slug = @slug AND is_public = 1;", connection))
        {
            bump.Parameters.AddWithValue("@slug", slug);
            bump.Parameters.AddWithValue("@inc", countView ? 1 : 0);
            if (await bump.ExecuteNonQueryAsync(cancellationToken) == 0) return null;
        }
        await using var command = new MySqlCommand(
            "SELECT b.user_id, b.set_id, b.views FROM binders b JOIN users u ON u.id = b.user_id WHERE b.slug = @slug AND u.active = 1;",
            connection);
        command.Parameters.AddWithValue("@slug", slug);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2))
            : null;
    }

    // ---------- Preços ----------

    /// <summary>Cartas que alguém tem: só essas são consultadas na Liga Pokémon.</summary>
    public async Task<IReadOnlyList<PricingTarget>> GetPricingTargetsAsync(
        DateTime? checkedBefore, bool neverChecked, int? limit, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT c.id, c.name, c.number, s.printed_total, c.liga_url, c.image_small
            FROM cards c
            JOIN card_sets s ON s.id = c.set_id
            WHERE EXISTS (SELECT 1 FROM user_cards uc WHERE uc.card_id = c.id)
              AND (@never = 0 OR c.price_checked_at IS NULL)
              AND (@before IS NULL OR c.price_checked_at IS NULL OR c.price_checked_at < @before)
            ORDER BY c.price_checked_at IS NOT NULL, c.price_checked_at, c.id
            LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("@never", neverChecked);
        command.Parameters.AddWithValue("@before", (object?)checkedBefore ?? DBNull.Value);
        command.Parameters.AddWithValue("@limit", limit ?? int.MaxValue);
        var list = new List<PricingTarget>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new PricingTarget(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        return list;
    }

    public async Task MarkPriceCheckedAsync(string cardId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("UPDATE cards SET price_checked_at = @now WHERE id = @id;", connection);
        command.Parameters.AddWithValue("@id", cardId);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdatePriceAsync(
        string cardId, string ligaUrl, decimal? normal, decimal? foil, decimal? reverse, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            UPDATE cards SET liga_url = @url, price_normal = @n, price_foil = @f, price_reverse = @r,
                   price_updated_at = @now, price_checked_at = @now
            WHERE id = @id;
            """, connection);
        command.Parameters.AddWithValue("@id", cardId);
        command.Parameters.AddWithValue("@url", ligaUrl);
        command.Parameters.AddWithValue("@n", (object?)normal ?? DBNull.Value);
        command.Parameters.AddWithValue("@f", (object?)foil ?? DBNull.Value);
        command.Parameters.AddWithValue("@r", (object?)reverse ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Usa o link e o último preço que vieram das notas, sem sobrescrever o que já foi consultado.</summary>
    public async Task SeedLigaDataAsync(
        string cardId, string? ligaUrl, decimal? normal, decimal? foil, decimal? reverse, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            UPDATE cards SET
                liga_url = COALESCE(liga_url, @url),
                price_normal = COALESCE(price_normal, @n),
                price_foil = COALESCE(price_foil, @f),
                price_reverse = COALESCE(price_reverse, @r),
                price_updated_at = COALESCE(price_updated_at, IF(@n IS NULL AND @f IS NULL AND @r IS NULL, NULL, @now))
            WHERE id = @id;
            """, connection);
        command.Parameters.AddWithValue("@id", cardId);
        command.Parameters.AddWithValue("@url", (object?)ligaUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@n", (object?)normal ?? DBNull.Value);
        command.Parameters.AddWithValue("@f", (object?)foil ?? DBNull.Value);
        command.Parameters.AddWithValue("@r", (object?)reverse ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>O histórico antigo foi gravado com o id da página do Notion; passa a usar o id da carta.</summary>
    public async Task<IReadOnlyList<Guid>> GetOwnerIdsAsync(string cardId, CancellationToken cancellationToken)
    {
        var owners = new List<Guid>();
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT uc.user_id FROM user_cards uc JOIN users u ON u.id = uc.user_id
            WHERE uc.card_id = @card AND u.active = 1 AND (uc.qty_normal + uc.qty_foil + uc.qty_reverse) > 0;
            """, connection);
        command.Parameters.AddWithValue("@card", cardId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) owners.Add(reader.GetGuid(0));
        return owners;
    }

    public async Task<int> MigratePriceHistoryAsync(string fromPageId, string toCardId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            "UPDATE card_price_history SET page_id = @to WHERE page_id = @from;", connection);
        command.Parameters.AddWithValue("@from", fromPageId);
        command.Parameters.AddWithValue("@to", toCardId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PricePoint>> GetPriceHistoryAsync(string cardId, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT captured_at, normal_price, foil_price, reverse_foil_price
            FROM card_price_history WHERE page_id = @id
            ORDER BY captured_at DESC LIMIT @limit;
            """, connection);
        command.Parameters.AddWithValue("@id", cardId);
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 500));
        var list = new List<PricePoint>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            list.Add(new PricePoint(
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc)),
                NullableDecimal(reader, 1), NullableDecimal(reader, 2), NullableDecimal(reader, 3)));
        list.Reverse();
        return list;
    }

    // ---------- Admin ----------

    public async Task<(int Sets, int Cards, int PublicBinders)> GetStatsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT (SELECT COUNT(*) FROM card_sets), (SELECT COUNT(*) FROM cards),
                   (SELECT COUNT(*) FROM binders WHERE is_public = 1);
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (Convert.ToInt32(reader.GetValue(0)), Convert.ToInt32(reader.GetValue(1)), Convert.ToInt32(reader.GetValue(2)));
    }

    // ---------- Leitura ----------

    private static CardSet ReadSet(DbDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2),
        r.IsDBNull(3) ? null : DateOnly.FromDateTime(r.GetDateTime(3)),
        r.GetInt32(4), r.GetInt32(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        r.IsDBNull(7) ? null : r.GetString(7));

    private static Card ReadCard(DbDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        r.IsDBNull(7) ? null : r.GetString(7),
        NullableDecimal(r, 8), NullableDecimal(r, 9), NullableDecimal(r, 10),
        r.IsDBNull(11) ? null : new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(11), DateTimeKind.Utc)));

    private static decimal? NullableDecimal(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);

    private static string NewSlug(string setId) => SlugGenerator.New(setId);
}
