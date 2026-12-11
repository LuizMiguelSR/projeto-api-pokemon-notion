using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Models;
using PokemonNotionApi.Services;

namespace PokemonNotionApi.Controllers.Api;

/// <summary>Ações do usuário logado sobre a própria coleção. Exige o token antiforgery no header.</summary>
[ApiController]
[Route("api/me")]
[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
[EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
public sealed class MeController(ICatalogRepository catalog, ICustomBinderRepository customBinders, TcgDexImportService tcgDex, NewCardSignal newCards) : ControllerBase
{
    public sealed record QuantityRequest([Range(0, 99)] int Normal, [Range(0, 99)] int Foil, [Range(0, 99)] int Reverse);
    public sealed record ShareRequest(bool IsPublic);
    public sealed record AdjustRequest(CardVariant Variant, [Range(-1, 1)] int Delta = 1);

    [HttpPost("cards/{cardId}")]
    public async Task<IActionResult> SetQuantities(string cardId, QuantityRequest body, CancellationToken cancellationToken)
    {
        if (!CartasController.CardIdPattern().IsMatch(cardId)) return NotFound();
        var ok = await catalog.SetQuantitiesAsync(User.GetUserId()!.Value, cardId,
            body.Normal, body.Foil, body.Reverse, cancellationToken);
        if (ok && body.Normal + body.Foil + body.Reverse > 0) newCards.Poke();
        return ok
            ? Ok(new { cardId, body.Normal, body.Foil, body.Reverse, quantity = body.Normal + body.Foil + body.Reverse })
            : NotFound(new { error = "card_not_found" });
    }

    /// <summary>
    /// Soma ou tira uma unidade (normal, foil ou reverse). Se a carta ainda não está no catálogo,
    /// importa a coleção dela da TCGdex antes.
    /// </summary>
    [HttpPost("cards/{cardId}/adjust")]
    public async Task<IActionResult> Adjust(string cardId, AdjustRequest body, CancellationToken cancellationToken)
    {
        if (!CartasController.CardIdPattern().IsMatch(cardId) || !Enum.IsDefined(body.Variant) || body.Delta == 0)
            return BadRequest(new { error = "invalid_request" });

        try
        {
            if (!await tcgDex.EnsureCardAsync(cardId, cancellationToken)) return NotFound(new { error = "card_not_found" });
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "catalog_unavailable" });
        }

        var owned = await catalog.AdjustQuantityAsync(User.GetUserId()!.Value, cardId, body.Variant, body.Delta, cancellationToken);
        // Carta que nunca teve preço consultado: pede o preço da Liga já (o serviço ignora as que já têm).
        if (owned is { Quantity: > 0 } && owned.Card.PriceUpdatedAt is null) newCards.Poke();
        return owned is null
            ? NotFound(new { error = "card_not_found" })
            : Ok(new { cardId, owned.Normal, owned.Foil, reverse = owned.ReverseFoil, quantity = owned.Quantity });
    }

    [HttpPost("binders/{setId}/share")]
    public async Task<IActionResult> Share(string setId, ShareRequest body, CancellationToken cancellationToken)
    {
        if (!TcgDexImportService.SetIdPattern().IsMatch(setId) ||
            await catalog.GetSetAsync(setId, cancellationToken) is null)
            return NotFound(new { error = "set_not_found" });

        var share = await catalog.SetShareAsync(User.GetUserId()!.Value, setId, body.IsPublic, cancellationToken);
        return Ok(new { share.Slug, share.IsPublic, path = $"/b/{share.Slug}" });
    }

    [HttpPost("ficharios/{id:guid}/share")]
    public async Task<IActionResult> ShareCustom(Guid id, ShareRequest body, CancellationToken cancellationToken)
    {
        var binder = await customBinders.SetPublicAsync(id, User.GetUserId()!.Value, body.IsPublic, cancellationToken);
        return binder is null
            ? NotFound(new { error = "binder_not_found" })
            : Ok(new { binder.Slug, binder.IsPublic, path = $"/f/{binder.Slug}" });
    }
}
