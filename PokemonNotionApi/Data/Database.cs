using Microsoft.Extensions.Options;
using MySqlConnector;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Data;

public sealed class Database(IOptions<DatabaseOptions> options, ILogger<Database> logger)
{
    private readonly string _connectionString = options.Value.ConnectionString;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_connectionString);

    public async Task<MySqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new InvalidOperationException("Database:ConnectionString não configurada.");
        var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            logger.LogWarning("Database:ConnectionString vazia; o site vai subir sem dados.");
            return;
        }

        const int maxAttempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var connection = await OpenAsync(cancellationToken);
                foreach (var statement in Schema)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = statement;
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }
                await AddColumnIfMissingAsync(connection, "users", "invited_by", "CHAR(36) NULL", cancellationToken);
                // Quando a Liga foi consultada pela última vez (achando preço ou não): base do ciclo diário.
                await AddColumnIfMissingAsync(connection, "cards", "price_checked_at", "DATETIME(6) NULL", cancellationToken);
                return;
            }
            catch (MySqlException ex) when (attempt < maxAttempts)
            {
                logger.LogWarning("Banco indisponível ({Message}); tentativa {Attempt}/{Max}.", ex.Message, attempt, maxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
        }
    }

    /// <summary>MySQL 8 não tem ADD COLUMN IF NOT EXISTS: consulta o information_schema antes.</summary>
    private static async Task AddColumnIfMissingAsync(
        MySqlConnection connection, string table, string column, string definition, CancellationToken cancellationToken)
    {
        await using var check = new MySqlCommand("""
            SELECT COUNT(*) FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column;
            """, connection);
        check.Parameters.AddWithValue("@table", table);
        check.Parameters.AddWithValue("@column", column);
        if (Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken)) > 0) return;

        // table/column/definition são constantes do código, nunca entrada de usuário.
        await using var alter = new MySqlCommand($"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition};", connection);
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }

    private static readonly string[] Schema =
    [
        """
        CREATE TABLE IF NOT EXISTS users (
            id CHAR(36) NOT NULL PRIMARY KEY,
            google_sub_hash BINARY(32) NOT NULL,
            email_hash BINARY(32) NOT NULL,
            email_enc VARBINARY(1024) NOT NULL,
            name_enc VARBINARY(1024) NOT NULL,
            role VARCHAR(16) NOT NULL DEFAULT 'user',
            active TINYINT(1) NOT NULL DEFAULT 1,
            created_at DATETIME(6) NOT NULL,
            last_login_at DATETIME(6) NULL,
            UNIQUE KEY ux_users_google_sub (google_sub_hash),
            KEY ix_users_email_hash (email_hash)
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS card_sets (
            id VARCHAR(32) NOT NULL PRIMARY KEY,
            name VARCHAR(128) NOT NULL,
            series VARCHAR(128) NOT NULL,
            release_date DATE NULL,
            printed_total INT NOT NULL,
            total INT NOT NULL,
            logo_url VARCHAR(512) NULL,
            symbol_url VARCHAR(512) NULL,
            imported_at DATETIME(6) NOT NULL
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS cards (
            id VARCHAR(48) NOT NULL PRIMARY KEY,
            set_id VARCHAR(32) NOT NULL,
            number VARCHAR(16) NOT NULL,
            sort_order INT NOT NULL,
            name VARCHAR(128) NOT NULL,
            rarity VARCHAR(64) NULL,
            card_type VARCHAR(64) NULL,
            image_small VARCHAR(512) NULL,
            image_large VARCHAR(512) NULL,
            liga_url VARCHAR(1024) NULL,
            price_normal DECIMAL(12,2) NULL,
            price_foil DECIMAL(12,2) NULL,
            price_reverse DECIMAL(12,2) NULL,
            price_updated_at DATETIME(6) NULL,
            KEY ix_cards_set_order (set_id, sort_order),
            CONSTRAINT fk_cards_set FOREIGN KEY (set_id) REFERENCES card_sets(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS user_cards (
            user_id CHAR(36) NOT NULL,
            card_id VARCHAR(48) NOT NULL,
            qty_normal SMALLINT NOT NULL DEFAULT 0,
            qty_foil SMALLINT NOT NULL DEFAULT 0,
            qty_reverse SMALLINT NOT NULL DEFAULT 0,
            updated_at DATETIME(6) NOT NULL,
            PRIMARY KEY (user_id, card_id),
            KEY ix_user_cards_card (card_id),
            CONSTRAINT fk_user_cards_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
            CONSTRAINT fk_user_cards_card FOREIGN KEY (card_id) REFERENCES cards(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS binders (
            user_id CHAR(36) NOT NULL,
            set_id VARCHAR(32) NOT NULL,
            slug VARCHAR(40) NOT NULL,
            is_public TINYINT(1) NOT NULL DEFAULT 0,
            views INT NOT NULL DEFAULT 0,
            created_at DATETIME(6) NOT NULL,
            PRIMARY KEY (user_id, set_id),
            UNIQUE KEY ux_binders_slug (slug),
            CONSTRAINT fk_binders_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
            CONSTRAINT fk_binders_set FOREIGN KEY (set_id) REFERENCES card_sets(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS custom_binders (
            id CHAR(36) NOT NULL PRIMARY KEY,
            user_id CHAR(36) NOT NULL,
            name VARCHAR(80) NOT NULL,
            description VARCHAR(280) NULL,
            slug VARCHAR(40) NOT NULL,
            is_public TINYINT(1) NOT NULL DEFAULT 0,
            views INT NOT NULL DEFAULT 0,
            created_at DATETIME(6) NOT NULL,
            updated_at DATETIME(6) NOT NULL,
            UNIQUE KEY ux_custom_binders_slug (slug),
            KEY ix_custom_binders_user (user_id),
            CONSTRAINT fk_custom_binders_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS custom_binder_cards (
            binder_id CHAR(36) NOT NULL,
            card_id VARCHAR(48) NOT NULL,
            position INT NOT NULL,
            added_at DATETIME(6) NOT NULL,
            PRIMARY KEY (binder_id, card_id),
            KEY ix_custom_binder_cards_order (binder_id, position),
            CONSTRAINT fk_cbc_binder FOREIGN KEY (binder_id) REFERENCES custom_binders(id) ON DELETE CASCADE,
            CONSTRAINT fk_cbc_card FOREIGN KEY (card_id) REFERENCES cards(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS binder_ratings (
            binder_kind VARCHAR(8) NOT NULL,
            binder_slug VARCHAR(40) NOT NULL,
            user_id CHAR(36) NOT NULL,
            stars TINYINT NOT NULL,
            rated_at DATETIME(6) NOT NULL,
            PRIMARY KEY (binder_kind, binder_slug, user_id),
            CONSTRAINT ck_binder_ratings_stars CHECK (stars BETWEEN 1 AND 5),
            CONSTRAINT fk_binder_ratings_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS user_sessions (
            id CHAR(36) NOT NULL PRIMARY KEY,
            user_id CHAR(36) NOT NULL,
            created_at DATETIME(6) NOT NULL,
            last_seen_at DATETIME(6) NOT NULL,
            expires_at DATETIME(6) NOT NULL,
            revoked_at DATETIME(6) NULL,
            device VARCHAR(80) NOT NULL,
            ip_prefix VARCHAR(48) NOT NULL,
            KEY ix_user_sessions_user (user_id, revoked_at),
            CONSTRAINT fk_user_sessions_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS conversations (
            id CHAR(36) NOT NULL PRIMARY KEY,
            user_low CHAR(36) NOT NULL,
            user_high CHAR(36) NOT NULL,
            created_at DATETIME(6) NOT NULL,
            last_message_at DATETIME(6) NOT NULL,
            UNIQUE KEY ux_conversations_pair (user_low, user_high),
            KEY ix_conversations_high (user_high),
            CONSTRAINT fk_conv_low FOREIGN KEY (user_low) REFERENCES users(id) ON DELETE CASCADE,
            CONSTRAINT fk_conv_high FOREIGN KEY (user_high) REFERENCES users(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS messages (
            id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
            conversation_id CHAR(36) NOT NULL,
            sender_id CHAR(36) NOT NULL,
            body_enc VARBINARY(4200) NOT NULL,
            context_kind VARCHAR(8) NULL,
            context_slug VARCHAR(40) NULL,
            created_at DATETIME(6) NOT NULL,
            read_at DATETIME(6) NULL,
            KEY ix_messages_conversation (conversation_id, id),
            KEY ix_messages_sender_time (sender_id, created_at),
            CONSTRAINT fk_messages_conv FOREIGN KEY (conversation_id) REFERENCES conversations(id) ON DELETE CASCADE,
            CONSTRAINT fk_messages_sender FOREIGN KEY (sender_id) REFERENCES users(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS message_cards (
            message_id BIGINT NOT NULL,
            card_id VARCHAR(48) NOT NULL,
            PRIMARY KEY (message_id, card_id),
            CONSTRAINT fk_mc_message FOREIGN KEY (message_id) REFERENCES messages(id) ON DELETE CASCADE,
            CONSTRAINT fk_mc_card FOREIGN KEY (card_id) REFERENCES cards(id) ON DELETE CASCADE
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS reports (
            id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
            reporter_id CHAR(36) NULL,
            reported_user_id CHAR(36) NOT NULL,
            target_kind VARCHAR(8) NOT NULL,
            message_id BIGINT NULL,
            binder_kind VARCHAR(8) NULL,
            binder_slug VARCHAR(40) NULL,
            reason VARCHAR(20) NOT NULL,
            details_enc VARBINARY(1200) NULL,
            status VARCHAR(12) NOT NULL DEFAULT 'aberta',
            created_at DATETIME(6) NOT NULL,
            resolved_by CHAR(36) NULL,
            resolved_at DATETIME(6) NULL,
            resolution VARCHAR(20) NULL,
            KEY ix_reports_status (status, created_at),
            KEY ix_reports_reported (reported_user_id),
            CONSTRAINT fk_reports_reporter FOREIGN KEY (reporter_id) REFERENCES users(id) ON DELETE SET NULL,
            CONSTRAINT fk_reports_reported FOREIGN KEY (reported_user_id) REFERENCES users(id) ON DELETE CASCADE,
            CONSTRAINT fk_reports_message FOREIGN KEY (message_id) REFERENCES messages(id) ON DELETE SET NULL
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS site_settings (
            name VARCHAR(40) NOT NULL PRIMARY KEY,
            value VARCHAR(200) NOT NULL,
            updated_at DATETIME(6) NOT NULL
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS invites (
            id CHAR(36) NOT NULL PRIMARY KEY,
            code_hash BINARY(32) NOT NULL,
            created_by CHAR(36) NOT NULL,
            created_at DATETIME(6) NOT NULL,
            expires_at DATETIME(6) NOT NULL,
            used_by CHAR(36) NULL,
            used_at DATETIME(6) NULL,
            UNIQUE KEY ux_invites_code (code_hash),
            KEY ix_invites_creator (created_by),
            CONSTRAINT fk_invites_creator FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE CASCADE,
            CONSTRAINT fk_invites_used_by FOREIGN KEY (used_by) REFERENCES users(id) ON DELETE SET NULL
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS card_price_history (
            id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
            page_id VARCHAR(64) NOT NULL,
            card_name VARCHAR(255) NULL,
            card_number VARCHAR(64) NULL,
            source_url TEXT NOT NULL,
            image_url TEXT NULL,
            normal_price DECIMAL(12,2) NULL,
            foil_price DECIMAL(12,2) NULL,
            reverse_foil_price DECIMAL(12,2) NULL,
            captured_at DATETIME(6) NOT NULL,
            INDEX ix_card_price_history_page_captured (page_id, captured_at)
        );
        """
    ];
}
