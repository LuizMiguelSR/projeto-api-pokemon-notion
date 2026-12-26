using System.Data.Common;
using MySqlConnector;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

/// <summary>Fichários montados pelo usuário com cartas que ele tem, de qualquer coleção.</summary>
public sealed class CustomBinderRepository(Database db, ICatalogRepository catalog, IRatingRepository ratings) : ICustomBinderRepository
{
    private const string BinderColumns = """
        b.id, b.user_id, b.name, b.description, b.slug, b.is_public, b.views, b.updated_at,
        (SELECT COUNT(*) FROM custom_binder_cards x WHERE x.binder_id = b.id),
        (SELECT SUBSTRING_INDEX(GROUP_CONCAT(c.image_small ORDER BY x.position SEPARATOR ' '), ' ', 3)
           FROM custom_binder_cards x JOIN cards c ON c.id = x.card_id WHERE x.binder_id = b.id)
        """;

    public async Task<IReadOnlyList<CustomBinder>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            $"SELECT {BinderColumns} FROM custom_binders b WHERE b.user_id = @user ORDER BY b.updated_at DESC;", connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        var list = new List<CustomBinder>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) list.Add(Read(reader));
        return list;
    }

    public async Task<CustomBinder?> GetAsync(Guid binderId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(
            $"SELECT {BinderColumns} FROM custom_binders b WHERE b.id = @id AND b.user_id = @user;", connection);
        command.Parameters.AddWithValue("@id", binderId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public async Task<Guid?> CreateAsync(Guid userId, string name, string? description, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var count = new MySqlCommand("SELECT COUNT(*) FROM custom_binders WHERE user_id = @user;", connection))
        {
            count.Parameters.AddWithValue("@user", userId.ToString());
            if (Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken)) >= ICustomBinderRepository.MaxBindersPerUser)
                return null;
        }

        var id = Guid.NewGuid();
        await using var command = new MySqlCommand("""
            INSERT INTO custom_binders (id, user_id, name, description, slug, is_public, views, created_at, updated_at)
            VALUES (@id, @user, @name, @description, @slug, 0, 0, @now, @now);
            """, connection);
        command.Parameters.AddWithValue("@id", id.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@description", (object?)description ?? DBNull.Value);
        command.Parameters.AddWithValue("@slug", SlugGenerator.New(name));
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }

    public async Task<bool> UpdateAsync(Guid binderId, Guid userId, string name, string? description, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            UPDATE custom_binders SET name = @name, description = @description, updated_at = @now
            WHERE id = @id AND user_id = @user;
            """, connection);
        command.Parameters.AddWithValue("@id", binderId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@description", (object?)description ?? DBNull.Value);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> DeleteAsync(Guid binderId, Guid userId, CancellationToken cancellationToken)
    {
        // As notas são ligadas ao slug (não há FK): apaga junto com o fichário.
        if (await GetAsync(binderId, userId, cancellationToken) is { } existing)
            await ratings.DeleteForBinderAsync(Models.BinderKind.Custom, existing.Slug, cancellationToken);
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("DELETE FROM custom_binders WHERE id = @id AND user_id = @user;", connection);
        command.Parameters.AddWithValue("@id", binderId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<CustomBinder?> SetPublicAsync(Guid binderId, Guid userId, bool isPublic, CancellationToken cancellationToken)
    {
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand(
            "UPDATE custom_binders SET is_public = @public WHERE id = @id AND user_id = @user;", connection))
        {
            command.Parameters.AddWithValue("@id", binderId.ToString());
            command.Parameters.AddWithValue("@user", userId.ToString());
            command.Parameters.AddWithValue("@public", isPublic);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        return await GetAsync(binderId, userId, cancellationToken);
    }

    public async Task<IReadOnlyList<BinderSlot>> GetCardsAsync(Guid binderId, Guid ownerId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT x.card_id FROM custom_binder_cards x WHERE x.binder_id = @id ORDER BY x.position;
            """, connection);
        command.Parameters.AddWithValue("@id", binderId.ToString());
        var ids = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetString(0));

        // Quantidades atuais do dono: se ele deixar de ter a carta, ela aparece apagada.
        var owned = (await catalog.GetOwnedCardsAsync(ownerId, cancellationToken)).ToDictionary(o => o.Card.Id);
        var slots = new List<BinderSlot>(ids.Count);
        foreach (var id in ids)
        {
            if (owned.TryGetValue(id, out var o)) slots.Add(new BinderSlot(o.Card, o));
            else if (await catalog.GetCardAsync(id, cancellationToken) is { } card) slots.Add(new BinderSlot(card, null));
        }
        return slots;
    }

    public async Task<AddToBinderResult> AddCardAsync(Guid binderId, Guid userId, string cardId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var check = new MySqlCommand("""
            SELECT
              (SELECT COUNT(*) FROM custom_binders WHERE id = @id AND user_id = @user),
              (SELECT COUNT(*) FROM user_cards WHERE user_id = @user AND card_id = @card
                 AND qty_normal + qty_foil + qty_reverse > 0),
              (SELECT COUNT(*) FROM custom_binder_cards WHERE binder_id = @id),
              (SELECT COUNT(*) FROM custom_binder_cards WHERE binder_id = @id AND card_id = @card);
            """, connection);
        check.Parameters.AddWithValue("@id", binderId.ToString());
        check.Parameters.AddWithValue("@user", userId.ToString());
        check.Parameters.AddWithValue("@card", cardId);
        int binder, owned, count, already;
        await using (var reader = await check.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            binder = Convert.ToInt32(reader.GetValue(0));
            owned = Convert.ToInt32(reader.GetValue(1));
            count = Convert.ToInt32(reader.GetValue(2));
            already = Convert.ToInt32(reader.GetValue(3));
        }

        if (binder == 0) return AddToBinderResult.BinderNotFound;
        if (already > 0) return AddToBinderResult.AlreadyThere;
        if (owned == 0) return AddToBinderResult.NotOwned;
        if (count >= ICustomBinderRepository.MaxCardsPerBinder) return AddToBinderResult.BinderFull;

        await using var insert = new MySqlCommand("""
            INSERT IGNORE INTO custom_binder_cards (binder_id, card_id, position, added_at)
            SELECT @id, @card, COALESCE(MAX(position), 0) + 1, @now FROM custom_binder_cards WHERE binder_id = @id;
            UPDATE custom_binders SET updated_at = @now WHERE id = @id;
            """, connection);
        insert.Parameters.AddWithValue("@id", binderId.ToString());
        insert.Parameters.AddWithValue("@card", cardId);
        insert.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return AddToBinderResult.Added;
    }

    public async Task<bool> RemoveCardAsync(Guid binderId, Guid userId, string cardId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            DELETE x FROM custom_binder_cards x
            JOIN custom_binders b ON b.id = x.binder_id
            WHERE x.binder_id = @id AND b.user_id = @user AND x.card_id = @card;
            """, connection);
        command.Parameters.AddWithValue("@id", binderId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        command.Parameters.AddWithValue("@card", cardId);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<CustomBinder?> OpenPublicAsync(string slug, bool countView, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using (var bump = new MySqlCommand("""
            UPDATE custom_binders b JOIN users u ON u.id = b.user_id
            SET b.views = b.views + @inc
            WHERE b.slug = @slug AND b.is_public = 1 AND u.active = 1;
            """, connection))
        {
            bump.Parameters.AddWithValue("@slug", slug);
            bump.Parameters.AddWithValue("@inc", countView ? 1 : 0);
            if (await bump.ExecuteNonQueryAsync(cancellationToken) == 0) return null;
        }
        await using var command = new MySqlCommand(
            $"SELECT {BinderColumns} FROM custom_binders b WHERE b.slug = @slug;", connection);
        command.Parameters.AddWithValue("@slug", slug);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    private static CustomBinder Read(DbDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4),
        Convert.ToBoolean(r.GetValue(5)), r.GetInt32(6), Convert.ToInt32(r.GetValue(8)),
        r.IsDBNull(9) ? null : r.GetString(9),
        new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(7), DateTimeKind.Utc)));
}
