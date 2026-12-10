using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

/// <summary>Fichários montados pelo usuário com qualquer carta que ele tenha, de várias coleções.</summary>
[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
[Route("ficharios")]
public sealed class FichariosController(ICustomBinderRepository binders, ICatalogRepository catalog) : Controller
{
    private const int MaxCardsPerRequest = 200;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        return View(new CustomBindersViewModel
        {
            Binders = await binders.ListAsync(userId, cancellationToken),
            OwnedCards = (await catalog.GetOwnedCardsAsync(userId, cancellationToken)).Count
        });
    }

    [HttpPost("")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> Criar(string? name, string? description, CancellationToken cancellationToken)
    {
        if (!TryClean(name, description, out var cleanName, out var cleanDescription))
        {
            TempData["Flash"] = InvalidTextMessage(name, description);
            return RedirectToAction(nameof(Index));
        }
        var id = await binders.CreateAsync(User.GetUserId()!.Value, cleanName, cleanDescription, cancellationToken);
        if (id is null)
        {
            TempData["Flash"] = $"Limite de {ICustomBinderRepository.MaxBindersPerUser} fichários atingido.";
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction(nameof(Detalhe), new { id });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Detalhe(Guid id, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var binder = await binders.GetAsync(id, userId, cancellationToken);
        if (binder is null) return NotFound();

        var slots = await binders.GetCardsAsync(id, userId, cancellationToken);
        var inBinder = slots.Select(s => s.Card.Id).ToHashSet();
        var owned = await catalog.GetOwnedCardsAsync(userId, cancellationToken);
        var sets = await catalog.GetSetProgressAsync(userId, cancellationToken);
        return View(new CustomBinderViewModel
        {
            Binder = binder,
            Slots = slots,
            Editable = true,
            Available = owned.Where(o => !inBinder.Contains(o.Card.Id))
                .OrderBy(o => o.Card.SetId).ThenBy(o => o.Card.Number.PadLeft(6, '0'), StringComparer.Ordinal).ToList(),
            SetNames = sets.ToDictionary(s => s.Set.Id, s => s.Set.Name)
        });
    }

    [HttpPost("{id:guid}/editar")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> Editar(Guid id, string? name, string? description, CancellationToken cancellationToken)
    {
        if (!TryClean(name, description, out var cleanName, out var cleanDescription))
            TempData["Flash"] = InvalidTextMessage(name, description);
        else if (!await binders.UpdateAsync(id, User.GetUserId()!.Value, cleanName, cleanDescription, cancellationToken))
            return NotFound();
        return RedirectToAction(nameof(Detalhe), new { id });
    }

    [HttpPost("{id:guid}/excluir")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> Excluir(Guid id, CancellationToken cancellationToken)
    {
        if (!await binders.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken)) return NotFound();
        TempData["Flash"] = "Fichário excluído. Suas cartas continuam na coleção.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:guid}/cartas")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> AdicionarCartas(Guid id, List<string>? cardIds, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var valid = (cardIds ?? []).Where(c => CartasController.CardIdPattern().IsMatch(c)).Distinct().Take(MaxCardsPerRequest).ToList();
        var added = 0;
        foreach (var cardId in valid)
        {
            var result = await binders.AddCardAsync(id, userId, cardId, cancellationToken);
            if (result == AddToBinderResult.BinderNotFound) return NotFound();
            if (result == AddToBinderResult.BinderFull)
            {
                TempData["Flash"] = $"O fichário chegou ao limite de {ICustomBinderRepository.MaxCardsPerBinder} cartas.";
                break;
            }
            if (result == AddToBinderResult.Added) added++;
        }
        TempData["Flash"] ??= added switch
        {
            0 => "Nenhuma carta adicionada.",
            1 => "1 carta adicionada.",
            _ => $"{added} cartas adicionadas."
        };
        return RedirectToAction(nameof(Detalhe), new { id });
    }

    /// <summary>Da página da carta: põe uma carta num fichário e volta para a carta.</summary>
    [HttpPost("adicionar")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> AdicionarDaCarta(Guid binderId, string? cardId, CancellationToken cancellationToken)
    {
        if (cardId is null || !CartasController.CardIdPattern().IsMatch(cardId)) return NotFound();
        TempData["Flash"] = await binders.AddCardAsync(binderId, User.GetUserId()!.Value, cardId, cancellationToken) switch
        {
            AddToBinderResult.Added => "Carta colocada no fichário.",
            AddToBinderResult.AlreadyThere => "Essa carta já está nesse fichário.",
            AddToBinderResult.NotOwned => "Só dá para pôr no fichário cartas que você tem.",
            AddToBinderResult.BinderFull => "Esse fichário está cheio.",
            _ => "Fichário não encontrado."
        };
        return Redirect("/cartas/" + Uri.EscapeDataString(cardId));
    }

    [HttpPost("{id:guid}/cartas/remover")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> RemoverCarta(Guid id, string? cardId, CancellationToken cancellationToken)
    {
        if (cardId is not null && CartasController.CardIdPattern().IsMatch(cardId))
            await binders.RemoveCardAsync(id, User.GetUserId()!.Value, cardId, cancellationToken);
        return RedirectToAction(nameof(Detalhe), new { id });
    }

    private static bool TryClean(string? name, string? description, out string cleanName, out string? cleanDescription)
    {
        cleanName = (name ?? "").Trim();
        cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        return cleanName.Length is >= 1 and <= 80 && (cleanDescription?.Length ?? 0) <= 280 &&
               !cleanName.Any(char.IsControl) && !(cleanDescription?.Any(c => char.IsControl(c) && c != '\n') ?? false) &&
               !Services.ProfanityFilter.ContainsProfanity(cleanName) && !Services.ProfanityFilter.ContainsProfanity(cleanDescription);
    }

    private static string InvalidTextMessage(string? name, string? description) =>
        Services.ProfanityFilter.ContainsProfanity(name) || Services.ProfanityFilter.ContainsProfanity(description)
            ? "O nome ou a descrição tem palavrões ou ofensas. Fichários podem ficar públicos: veja as regras."
            : "Dê um nome de até 80 caracteres (descrição até 280).";
}
