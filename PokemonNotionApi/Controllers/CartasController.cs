using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Services;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
public sealed partial class CartasController(
    ICatalogRepository catalog, ICustomBinderRepository customBinders, TcgDexImportService tcgDex,
    IServiceScopeFactory scopes, ILogger<CartasController> logger) : Controller
{
    [GeneratedRegex(@"^[A-Za-z0-9.\-]{1,48}$")]
    public static partial Regex CardIdPattern();

    [HttpGet("minhas-cartas")]
    public async Task<IActionResult> MinhasCartas(string? view, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var sets = (await catalog.GetSetProgressAsync(userId, cancellationToken)).ToDictionary(s => s.Set.Id, s => s.Set);
        var cards = (await catalog.GetOwnedCardsAsync(userId, cancellationToken)).OrderByDescending(c => c.Value).ToList();
        return View(new MyCardsViewModel
        {
            View = view == "colecao" ? "colecao" : "lista",
            Cards = cards,
            BySet = cards.Where(c => sets.ContainsKey(c.Card.SetId))
                .GroupBy(c => sets[c.Card.SetId]).OrderByDescending(g => g.Count()).ToList(),
            SetNames = sets.ToDictionary(s => s.Key, s => s.Value.Name)
        });
    }

    [HttpGet("cartas/adicionar")]
    [EnableRateLimiting(ServiceCollectionExtensions.SearchRateLimit)]
    public async Task<IActionResult> Adicionar(string? q, CancellationToken cancellationToken)
    {
        q = q?.Trim();
        var model = new AddCardsViewModel { Query = q ?? string.Empty };
        if (string.IsNullOrEmpty(q)) return View(model);
        if (q.Length is < 2 or > 60)
        {
            model.Error = "Digite de 2 a 60 caracteres.";
            return View(model);
        }

        try
        {
            var results = await tcgDex.SearchAsync(q, cancellationToken);
            var owned = (await catalog.GetOwnedCardsAsync(User.GetUserId()!.Value, cancellationToken))
                .ToDictionary(o => o.Card.Id);
            var known = await catalog.GetCardsAsync(results.Select(r => r.Id).ToList(), cancellationToken);
            model.Results = results.Select(r => new AddCardResult(r, owned.GetValueOrDefault(r.Id), known.GetValueOrDefault(r.Id))).ToList();
            await ImportMissingSetsAsync(results, cancellationToken);
        }
        catch (HttpRequestException)
        {
            model.Error = "A busca de cartas está fora do ar agora. Tente de novo em instantes.";
        }
        return View(model);
    }

    /// <summary>
    /// Coleções das cartas encontradas que ainda não estão no app entram no catálogo em segundo plano
    /// (até 3 por busca), para aparecerem em Coleções sem esperar alguém adicionar uma carta.
    /// </summary>
    private async Task ImportMissingSetsAsync(IReadOnlyList<TcgDexSearchResult> results, CancellationToken cancellationToken)
    {
        var missing = new List<string>();
        foreach (var setId in results.Select(r => r.SetId).Distinct())
        {
            if (missing.Count == 3) break;
            if (await catalog.GetSetAsync(setId, cancellationToken) is null) missing.Add(setId);
        }
        if (missing.Count == 0) return;
        _ = Task.Run(async () =>
        {
            foreach (var setId in missing)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<TcgDexImportService>().EnsureSetAsync(setId, CancellationToken.None);
                    logger.LogInformation("Coleção {SetId} importada a partir de uma busca.", setId);
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Não deu para importar a coleção {SetId}: {Message}", setId, ex.Message);
                }
            }
        });
    }

    [HttpGet("cartas/{cardId}")]
    public async Task<IActionResult> Detalhe(string cardId, CancellationToken cancellationToken)
    {
        if (!CardIdPattern().IsMatch(cardId)) return NotFound();
        var card = await catalog.GetCardAsync(cardId, cancellationToken);
        if (card is null) return NotFound();

        var set = (await catalog.GetSetAsync(card.SetId, cancellationToken))!;
        var userId = User.GetUserId()!.Value;
        var slot = (await catalog.GetBinderAsync(card.SetId, userId, cancellationToken)).FirstOrDefault(s => s.Card.Id == cardId);
        var history = await catalog.GetPriceHistoryAsync(cardId, 365, cancellationToken);
        return View(new CardDetailViewModel
        {
            Card = card,
            Set = set,
            Owned = slot?.Owned,
            History = history,
            Chart = PriceChartBuilder.Build(history),
            Binders = await customBinders.ListAsync(userId, cancellationToken)
        });
    }
}
