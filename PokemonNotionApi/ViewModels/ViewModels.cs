using PokemonNotionApi.Models;
using PokemonNotionApi.Services;

namespace PokemonNotionApi.ViewModels;


public sealed class HomeViewModel
{
    public bool IsSignedIn { get; init; }
    public IReadOnlyList<SetProgress> Sets { get; init; } = [];
    public IReadOnlyList<(RankedBinder Binder, string OwnerName)> TopRated { get; init; } = [];
    public int TotalOwned { get; init; }
    public decimal TotalValue { get; init; }
    /// <summary>As cartas mais caras da pessoa (pelo maior preço entre normal, foil e reverse).</summary>
    public IReadOnlyList<OwnedCard> TopCards { get; init; } = [];
    /// <summary>A coleção mais adiantada que ainda falta completar (ou a maior completa), ou null sem cartas.</summary>
    public SetProgress? MainSet { get; init; }
    public IReadOnlyList<BinderSlot> MainSlots { get; init; } = [];

    /// <summary>
    /// Duas páginas seguidas da coleção principal para o álbum da abertura: a mais cheia que ainda tem espaço vazio.
    /// </summary>
    public (int FirstPage, IReadOnlyList<BinderSlot> Slots) OpenSpread()
    {
        const int size = 18;
        var spreads = MainSlots.Chunk(size).Select((slots, i) => (FirstPage: i * 2 + 1, Slots: slots)).ToList();
        if (spreads.Count == 0) return (1, []);
        var best = spreads.OrderByDescending(s => s.Slots.Length == size)
            .ThenByDescending(s => s.Slots.Any(x => !x.IsOwned))
            .ThenByDescending(s => s.Slots.Count(x => x.IsOwned)).First();
        return (best.FirstPage, best.Slots);
    }
}

/// <summary>Uma carta clicável, que abre ampliada (partial _Figu). Preços já em reais.</summary>
public sealed record FiguView(string Name, string? Image, string Where)
{
    public string? ImageLarge { get; init; }
    public string? Rarity { get; init; }
    public string? Href { get; init; }
    public string? SetLogo { get; init; }
    public decimal? Normal { get; init; }
    public decimal? Foil { get; init; }
    public decimal? Reverse { get; init; }
    public int Quantity { get; init; }
    /// <summary>Mostra o selo ×N quando há mais de uma cópia.</summary>
    public bool ShowCount { get; init; }
    public bool Eager { get; init; }

    public static FiguView From(Card card, int quantity, string? where = null) => new(card.Name, card.ImageUrl, where ?? "#" + card.Number)
    {
        ImageLarge = card.ImageUrlLarge ?? card.ImageUrl,
        Rarity = card.Rarity,
        Href = "/cartas/" + card.Id,
        Normal = card.PriceNormal,
        Foil = card.PriceFoil,
        Reverse = card.PriceReverse,
        Quantity = quantity
    };
}

public sealed class CollectionsViewModel
{
    public IReadOnlyList<IGrouping<string, SetProgress>> Series { get; init; } = [];
}

/// <summary>O que o partial _Binder precisa: as casas do fichário e como editar.</summary>
public interface IBinderView
{
    IReadOnlyList<BinderSlot> Slots { get; }
    /// <summary>"quantities" (fichário de coleção), "custom" (fichário montado pelo usuário) ou null (só leitura).</summary>
    string? EditMode { get; }
    string EmptyMessage { get; }
    /// <summary>Quem está vendo um fichário alheio: id da carta → quantas ele mesmo tem (null se é o dono ou anônimo).</summary>
    IReadOnlyDictionary<string, int>? ViewerOwned { get; }
}

public sealed class BinderViewModel : IBinderView
{
    public string? EditMode => Editable ? "quantities" : null;
    public string EmptyMessage => "Esta coleção ainda não tem cartas importadas.";
    public required CardSet Set { get; init; }
    public IReadOnlyList<BinderSlot> Slots { get; init; } = [];
    public bool Editable { get; init; }
    public BinderShare? Share { get; init; }
    public string? OwnerName { get; init; }
    public RatingSummary Rating { get; init; } = RatingSummary.Empty;
    public IReadOnlyDictionary<string, int>? ViewerOwned { get; init; }
    public int Owned => Slots.Count(s => s.IsOwned);
    public decimal Value => Slots.Where(s => s.IsOwned).Sum(s => s.Owned!.Value);
    public int Percent => Set.Total == 0 ? 0 : (int)Math.Round(Owned * 100.0 / Set.Total);
}

public sealed class MyCardsViewModel
{
    public string View { get; init; } = "lista";
    public IReadOnlyList<OwnedCard> Cards { get; init; } = [];
    public IReadOnlyList<IGrouping<CardSet, OwnedCard>> BySet { get; init; } = [];
    public IReadOnlyDictionary<string, string> SetNames { get; init; } = new Dictionary<string, string>();
}

public sealed class CardDetailViewModel
{
    public required Card Card { get; init; }
    public required CardSet Set { get; init; }
    public OwnedCard? Owned { get; init; }
    public IReadOnlyList<PricePoint> History { get; init; } = [];
    public PriceChart? Chart { get; init; }
    public IReadOnlyList<CustomBinder> Binders { get; init; } = [];
}

/// <summary>Gráfico de preço montado no servidor (SVG sem JS, compatível com a CSP).</summary>
public sealed record PriceChart(int Width, int Height, string NormalPoints, string FoilPoints, string ReversePoints,
    decimal Min, decimal Max, DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>Cada captura, com a posição no gráfico, para o tooltip ao passar o mouse.</summary>
    public IReadOnlyList<ChartPoint> Points { get; init; } = [];
}

/// <summary>x/y no sistema do viewBox; n/f/r em reais (null = sem preço naquela captura).</summary>
public sealed record ChartPoint(double X, double? YN, double? YF, double? YR, DateTimeOffset At, decimal? N, decimal? F, decimal? R);

/// <param name="Known">A carta como está no catálogo do app (com preço), se já estiver.</param>
public sealed record AddCardResult(TcgDexSearchResult Card, OwnedCard? Owned, Card? Known = null);

public sealed class AddCardsViewModel
{
    public string Query { get; init; } = string.Empty;
    public IReadOnlyList<AddCardResult> Results { get; set; } = [];
    public string? Error { get; set; }
}

public sealed class AdminDashboardViewModel
{
    public IReadOnlyList<AppUser> Users { get; init; } = [];
    public IReadOnlyList<SetProgress> Sets { get; init; } = [];
    public IReadOnlyList<Services.BackgroundJobStatus> Jobs { get; init; } = [];
    public int TotalCards { get; init; }
    public int PublicBinders { get; init; }
    public Guid CurrentUserId { get; init; }
    public bool ObsidianImportEnabled { get; init; }
    public string ThemeSetting { get; init; } = Services.SeasonalThemeService.Auto;
    public int OpenReports { get; init; }
    public Services.SiteTheme? ThemeToday { get; init; }
}

public sealed class AdminUserViewModel
{
    public required AppUser User { get; init; }
    public IReadOnlyList<UserSession> Sessions { get; init; } = [];
    /// <summary>Por que não pode banir/excluir (própria conta ou dona), ou null.</summary>
    public string? ProtectedReason { get; init; }
    public IReadOnlyList<IGrouping<CardSet, OwnedCard>> BySet { get; init; } = [];
}

public sealed class ErrorViewModel
{
    public int StatusCode { get; init; }
    public string Title => StatusCode switch
    {
        404 => "Página não encontrada",
        403 => "Acesso negado",
        429 => "Muitas requisições",
        _ => "Algo deu errado"
    };
}

public sealed class InvitesViewModel
{
    public IReadOnlyList<Invite> Invites { get; init; } = [];
    public string? NewLink { get; init; }
}

public sealed class InviteLandingViewModel
{
    public required string Code { get; init; }
    public required string InviterName { get; init; }
}

public sealed class CustomBindersViewModel
{
    public IReadOnlyList<CustomBinder> Binders { get; init; } = [];
    public int OwnedCards { get; init; }
}

public sealed class CustomBinderViewModel : IBinderView
{
    public required CustomBinder Binder { get; init; }
    public IReadOnlyList<BinderSlot> Slots { get; init; } = [];
    public bool Editable { get; init; }
    public string? OwnerName { get; init; }
    public RatingSummary Rating { get; init; } = RatingSummary.Empty;
    public IReadOnlyDictionary<string, int>? ViewerOwned { get; init; }
    /// <summary>Cartas do dono que ainda não estão no fichário (para o seletor).</summary>
    public IReadOnlyList<OwnedCard> Available { get; init; } = [];
    public IReadOnlyDictionary<string, string> SetNames { get; init; } = new Dictionary<string, string>();
    public string? EditMode => Editable ? "custom" : null;
    public string EmptyMessage => Editable
        ? "Fichário vazio. Use “Adicionar cartas” para escolher entre as cartas que você tem."
        : "Este fichário ainda está vazio.";
    public decimal Value => Slots.Where(s => s.IsOwned).Sum(s => s.Owned!.Value);
}

public sealed class SessionsViewModel
{
    public IReadOnlyList<UserSession> Sessions { get; init; } = [];
    public Guid? CurrentSessionId { get; init; }
}

public sealed class ConversationViewModel
{
    public Guid ConversationId { get; init; }
    public Guid CurrentUserId { get; init; }
    public required string OtherName { get; init; }
    public bool OtherActive { get; init; }
    public IReadOnlyList<ChatMessage> Messages { get; init; } = [];
    /// <summary>Todas as conversas da pessoa, para a lista ao lado.</summary>
    public IReadOnlyList<ConversationSummary> Conversations { get; init; } = [];
}

public sealed class ReportsViewModel
{
    public IReadOnlyList<ReportView> Reports { get; init; } = [];
    public bool ShowAll { get; init; }
}
