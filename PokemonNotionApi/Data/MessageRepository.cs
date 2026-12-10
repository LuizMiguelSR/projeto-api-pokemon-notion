using MySqlConnector;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

/// <summary>Mensagens entre usuários. O texto fica cifrado (AES-GCM) amarrado ao id da conversa.</summary>
public sealed class MessageRepository(
    Database db, UserDataProtector protector, IUserRepository users, ICatalogRepository catalog) : IMessageRepository
{
    public const string BodyField = "message";

    public async Task<(SendResult Result, Guid? ConversationId, ChatMessage? Message)> SendAsync(
        Guid senderId, Guid recipientId, string body, IReadOnlyCollection<string> cardIds,
        string? contextKind, string? contextSlug, CancellationToken cancellationToken)
    {
        if (senderId == recipientId) return (SendResult.NotAllowed, null, null);
        var now = DateTime.UtcNow;
        await using var connection = await db.OpenAsync(cancellationToken);

        await using (var check = new MySqlCommand("""
            SELECT
              (SELECT COUNT(*) FROM users WHERE id = @sender AND active = 1),
              (SELECT COUNT(*) FROM users WHERE id = @recipient AND active = 1),
              (SELECT COUNT(*) FROM messages WHERE sender_id = @sender AND created_at > @hour);
            """, connection))
        {
            check.Parameters.AddWithValue("@sender", senderId.ToString());
            check.Parameters.AddWithValue("@recipient", recipientId.ToString());
            check.Parameters.AddWithValue("@hour", now.AddHours(-1));
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            if (Convert.ToInt32(reader.GetValue(0)) == 0) return (SendResult.NotAllowed, null, null);
            if (Convert.ToInt32(reader.GetValue(1)) == 0) return (SendResult.RecipientUnavailable, null, null);
            if (Convert.ToInt32(reader.GetValue(2)) >= IMessageRepository.MaxPerHour) return (SendResult.RateLimited, null, null);
        }

        var (low, high) = string.CompareOrdinal(senderId.ToString(), recipientId.ToString()) < 0
            ? (senderId, recipientId) : (recipientId, senderId);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var upsert = new MySqlCommand("""
            INSERT INTO conversations (id, user_low, user_high, created_at, last_message_at)
            VALUES (@id, @low, @high, @now, @now)
            ON DUPLICATE KEY UPDATE last_message_at = VALUES(last_message_at);
            """, connection, transaction))
        {
            upsert.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
            upsert.Parameters.AddWithValue("@low", low.ToString());
            upsert.Parameters.AddWithValue("@high", high.ToString());
            upsert.Parameters.AddWithValue("@now", now);
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        Guid conversationId;
        await using (var find = new MySqlCommand(
            "SELECT id FROM conversations WHERE user_low = @low AND user_high = @high;", connection, transaction))
        {
            find.Parameters.AddWithValue("@low", low.ToString());
            find.Parameters.AddWithValue("@high", high.ToString());
            conversationId = Guid.Parse((await find.ExecuteScalarAsync(cancellationToken))!.ToString()!);
        }

        long messageId;
        await using (var insert = new MySqlCommand("""
            INSERT INTO messages (conversation_id, sender_id, body_enc, context_kind, context_slug, created_at)
            VALUES (@conv, @sender, @body, @kind, @slug, @now);
            SELECT LAST_INSERT_ID();
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("@conv", conversationId.ToString());
            insert.Parameters.AddWithValue("@sender", senderId.ToString());
            insert.Parameters.AddWithValue("@body", protector.Encrypt(body, conversationId, BodyField));
            insert.Parameters.AddWithValue("@kind", (object?)contextKind ?? DBNull.Value);
            insert.Parameters.AddWithValue("@slug", (object?)contextSlug ?? DBNull.Value);
            insert.Parameters.AddWithValue("@now", now);
            messageId = Convert.ToInt64(await insert.ExecuteScalarAsync(cancellationToken));
        }

        var tagged = new List<Card>();
        foreach (var cardId in cardIds.Take(IMessageRepository.MaxCards))
        {
            await using var tag = new MySqlCommand("""
                INSERT IGNORE INTO message_cards (message_id, card_id)
                SELECT @message, id FROM cards WHERE id = @card;
                """, connection, transaction);
            tag.Parameters.AddWithValue("@message", messageId);
            tag.Parameters.AddWithValue("@card", cardId);
            await tag.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var cardId in cardIds.Take(IMessageRepository.MaxCards))
            if (await catalog.GetCardAsync(cardId, cancellationToken) is { } card) tagged.Add(card);
        var message = new ChatMessage(messageId, senderId, body, Utc(now), null, tagged,
            contextKind is { } k && contextSlug is { } sl ? BinderKind.PathPrefix(k) + sl : null);
        return (SendResult.Sent, conversationId, message);
    }

    public async Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = new List<(Guid Id, Guid Other, DateTime Last, int Unread, byte[]? Body, Guid? LastSender)>();
        await using (var connection = await db.OpenAsync(cancellationToken))
        await using (var command = new MySqlCommand("""
            SELECT c.id, IF(c.user_low = @user, c.user_high, c.user_low), c.last_message_at,
                   (SELECT COUNT(*) FROM messages m WHERE m.conversation_id = c.id AND m.sender_id <> @user AND m.read_at IS NULL),
                   (SELECT m.body_enc FROM messages m WHERE m.conversation_id = c.id ORDER BY m.id DESC LIMIT 1),
                   (SELECT m.sender_id FROM messages m WHERE m.conversation_id = c.id ORDER BY m.id DESC LIMIT 1)
            FROM conversations c
            WHERE c.user_low = @user OR c.user_high = @user
            ORDER BY c.last_message_at DESC
            LIMIT 100;
            """, connection))
        {
            command.Parameters.AddWithValue("@user", userId.ToString());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetDateTime(2),
                    Convert.ToInt32(reader.GetValue(3)), reader.IsDBNull(4) ? null : (byte[])reader[4],
                    reader.IsDBNull(5) ? null : reader.GetGuid(5)));
        }

        var list = new List<ConversationSummary>(rows.Count);
        foreach (var r in rows)
        {
            var preview = r.Body is null ? "" : protector.Decrypt(r.Body, r.Id, BodyField);
            if (preview.Length > 90) preview = preview[..90] + "…";
            list.Add(new ConversationSummary(r.Id, r.Other,
                await users.GetPublicNameAsync(r.Other, cancellationToken) ?? "Conta excluída",
                Utc(r.Last), r.Unread, preview, r.LastSender == userId));
        }
        return list;
    }

    public async Task<(Guid OtherUserId, IReadOnlyList<ChatMessage> Messages)?> OpenAsync(
        Guid conversationId, Guid userId, CancellationToken cancellationToken)
    {
        var other = await GetOtherParticipantAsync(conversationId, userId, cancellationToken);
        if (other is null) return null;

        var raw = new List<(long Id, Guid Sender, byte[] Body, DateTime At, DateTime? Read, string? Kind, string? Slug)>();
        var tags = new Dictionary<long, List<string>>();
        await using (var connection = await db.OpenAsync(cancellationToken))
        {
            await using (var command = new MySqlCommand("""
                SELECT id, sender_id, body_enc, created_at, read_at, context_kind, context_slug FROM messages
                WHERE conversation_id = @conv ORDER BY id DESC LIMIT 200;
                """, connection))
            {
                command.Parameters.AddWithValue("@conv", conversationId.ToString());
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    raw.Add((reader.GetInt64(0), reader.GetGuid(1), (byte[])reader[2], reader.GetDateTime(3),
                        reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
            }
            await using (var cards = new MySqlCommand("""
                SELECT mc.message_id, mc.card_id FROM message_cards mc
                JOIN messages m ON m.id = mc.message_id WHERE m.conversation_id = @conv;
                """, connection))
            {
                cards.Parameters.AddWithValue("@conv", conversationId.ToString());
                await using var reader = await cards.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (!tags.TryGetValue(reader.GetInt64(0), out var l)) tags[reader.GetInt64(0)] = l = [];
                    l.Add(reader.GetString(1));
                }
            }
        }
        await MarkReadAsync(conversationId, userId, cancellationToken);

        var cache = new Dictionary<string, Card?>();
        var messages = new List<ChatMessage>(raw.Count);
        foreach (var m in raw.OrderBy(m => m.Id))
        {
            var cards = new List<Card>();
            foreach (var id in tags.GetValueOrDefault(m.Id) ?? [])
            {
                if (!cache.TryGetValue(id, out var card)) cache[id] = card = await catalog.GetCardAsync(id, cancellationToken);
                if (card is not null) cards.Add(card);
            }
            messages.Add(new ChatMessage(m.Id, m.Sender, protector.Decrypt(m.Body, conversationId, BodyField),
                Utc(m.At), m.Read is { } r ? Utc(r) : null, cards,
                m.Kind is { } k && m.Slug is { } s ? BinderKind.PathPrefix(k) + s : null));
        }
        return (other.Value, messages);
    }

    public async Task<Guid?> GetOtherParticipantAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT IF(user_low = @user, user_high, user_low) FROM conversations
            WHERE id = @id AND (user_low = @user OR user_high = @user);
            """, connection);
        command.Parameters.AddWithValue("@id", conversationId.ToString());
        command.Parameters.AddWithValue("@user", userId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is { } v and not DBNull ? Guid.Parse(v.ToString()!) : null;
    }

    public async Task<Guid?> MarkReadAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken)
    {
        var other = await GetOtherParticipantAsync(conversationId, userId, cancellationToken);
        if (other is null) return null;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var read = new MySqlCommand("""
            UPDATE messages SET read_at = @now WHERE conversation_id = @conv AND sender_id <> @user AND read_at IS NULL;
            """, connection);
        read.Parameters.AddWithValue("@conv", conversationId.ToString());
        read.Parameters.AddWithValue("@user", userId.ToString());
        read.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await read.ExecuteNonQueryAsync(cancellationToken);
        return other;
    }

    public async Task<int> UnreadCountAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT COUNT(*) FROM messages m JOIN conversations c ON c.id = m.conversation_id
            WHERE (c.user_low = @user OR c.user_high = @user) AND m.sender_id <> @user AND m.read_at IS NULL;
            """, connection);
        command.Parameters.AddWithValue("@user", userId.ToString());
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<Guid?> GetSenderForRecipientAsync(long messageId, Guid recipientId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            SELECT m.sender_id FROM messages m JOIN conversations c ON c.id = m.conversation_id
            WHERE m.id = @id AND m.sender_id <> @user AND (c.user_low = @user OR c.user_high = @user);
            """, connection);
        command.Parameters.AddWithValue("@id", messageId);
        command.Parameters.AddWithValue("@user", recipientId.ToString());
        return await command.ExecuteScalarAsync(cancellationToken) is { } v and not DBNull ? Guid.Parse(v.ToString()!) : null;
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
