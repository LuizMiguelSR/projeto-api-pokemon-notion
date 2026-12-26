namespace PokemonNotionApi.Models;

public sealed record CardSet(
    string Id,
    string Name,
    string Series,
    DateOnly? ReleaseDate,
    int PrintedTotal,
    int Total,
    string? LogoUrl,
    string? SymbolUrl);

public sealed record Card(
    string Id,
    string SetId,
    string Number,
    string Name,
    string? Rarity,
    string? Type,
    string? ImageUrl,
    string? ImageUrlLarge,
    decimal? PriceNormal,
    decimal? PriceFoil,
    decimal? PriceReverse,
    DateTimeOffset? PriceUpdatedAt);

public sealed record OwnedCard(Card Card, int Normal, int Foil, int ReverseFoil)
{
    public int Quantity => Normal + Foil + ReverseFoil;
    public decimal Value =>
        Normal * (Card.PriceNormal ?? 0) +
        Foil * (Card.PriceFoil ?? Card.PriceNormal ?? 0) +
        ReverseFoil * (Card.PriceReverse ?? Card.PriceNormal ?? 0);
}

public sealed record SetProgress(CardSet Set, int Owned, decimal Value)
{
    public int Percent => Set.Total == 0 ? 0 : (int)Math.Round(Owned * 100.0 / Set.Total);
}

public sealed record BinderSlot(Card Card, OwnedCard? Owned)
{
    public bool IsOwned => Owned is { Quantity: > 0 };
}

public sealed record BinderShare(string Slug, bool IsPublic, int Views);

public sealed record SharedBinder(string Slug, Guid OwnerId, string OwnerName, CardSet Set, int Views, int Owned);

public sealed record AppUser(
    Guid Id,
    string DisplayName,
    string MaskedEmail,
    string Role,
    int Cards,
    int Binders,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    bool Active)
{
    public bool IsAdmin => Role == Roles.Admin;
}

public sealed record PricePoint(DateTimeOffset At, decimal? Normal, decimal? Foil, decimal? Reverse);

public sealed record UserAccount(Guid Id, string Name, string Email, string Role, bool Active);

public enum SignInStatus { Ok, Blocked, InviteRequired, InviteInvalid }

public sealed record SignInResult(SignInStatus Status, UserAccount? Account = null);

public sealed record PricingTarget(string CardId, string Name, string Number, int PrintedTotal, string? LigaUrl, string? ImageUrl);

public sealed record CustomBinder(
    Guid Id, Guid OwnerId, string Name, string? Description, string Slug, bool IsPublic, int Views,
    int CardCount, string? CoverImages, DateTimeOffset UpdatedAt)
{
    /// <summary>Imagens das primeiras cartas (até 3), para a capa em leque.</summary>
    public IReadOnlyList<string> Covers => CoverList.Split(CoverImages);
}

/// <summary>O banco devolve as capas numa coluna só, separadas por espaço (URL não tem espaço).</summary>
internal static class CoverList
{
    public static IReadOnlyList<string> Split(string? images) =>
        images?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
}

public sealed record Invite(
    Guid Id, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? UsedAt, string? UsedByName)
{
    public bool IsUsed => UsedAt is not null;
    public bool IsExpired => !IsUsed && ExpiresAt <= DateTimeOffset.UtcNow;
    public bool IsPending => !IsUsed && !IsExpired;
}

/// <summary>Tipo de fichário compartilhado: de coleção (/b/) ou personalizado (/f/).</summary>
public static class BinderKind
{
    public const string Set = "set";
    public const string Custom = "custom";
    public static string PathPrefix(string kind) => kind == Custom ? "/f/" : "/b/";
}

public sealed record RatingSummary(double Average, int Count, int? Mine, bool CanRate)
{
    public static readonly RatingSummary Empty = new(0, 0, null, false);
    public int RoundedAverage => (int)Math.Round(Average, MidpointRounding.AwayFromZero);
}

public sealed record RankedBinder(
    string Kind, string Slug, string Title, string? Subtitle, string? Images, Guid OwnerId,
    double Average, int RatingCount, int Views)
{
    public string Path => BinderKind.PathPrefix(Kind) + Slug;
    /// <summary>Logo da coleção ou as primeiras cartas (até 3) do fichário personalizado.</summary>
    public IReadOnlyList<string> Covers => CoverList.Split(Images);
}

public sealed record UserSession(
    Guid Id, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, DateTimeOffset ExpiresAt, string Device, string IpPrefix);

public sealed record ConversationSummary(
    Guid Id, Guid OtherUserId, string OtherName, DateTimeOffset LastMessageAt, int Unread, string Preview, bool LastFromMe);

public sealed record ChatMessage(
    long Id, Guid SenderId, string Body, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt,
    IReadOnlyList<Card> Cards, string? ContextPath);

public enum SendResult { Sent, RateLimited, RecipientUnavailable, NotAllowed }

public static class ReportReasons
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["ofensa"] = "Ofensa ou palavrão",
        ["assedio"] = "Assédio ou ameaça",
        ["discriminacao"] = "Discriminação ou discurso de ódio",
        ["golpe"] = "Golpe ou fraude em troca/venda",
        ["spam"] = "Spam ou propaganda",
        ["conteudo"] = "Conteúdo impróprio no fichário",
        ["outro"] = "Outro motivo",
    };
}

public sealed record ReportView(
    long Id, DateTimeOffset CreatedAt, string Status, string? Resolution,
    string ReporterName, Guid ReportedUserId, string ReportedName, bool ReportedActive, int ReportsAgainstUser,
    string TargetKind, string Reason, string? Details,
    string? MessageBody, DateTimeOffset? MessageAt, string? BinderPath);

public enum CardVariant { Normal, Foil, Reverse }

public static class Roles
{
    public const string Admin = "admin";
    public const string User = "user";
}
