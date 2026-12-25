using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Models;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

/// <summary>Fichários públicos, só leitura, e a avaliação por estrelas. Não expõe e-mail nem id do dono.</summary>
// [AllowAnonymous] fica em cada página, não na classe: na classe ele anularia o [Authorize] das avaliações.
[EnableRateLimiting(ServiceCollectionExtensions.PublicRateLimit)]
public sealed partial class CompartilhadoController(
    ICatalogRepository catalog,
    IUserRepository users,
    ICustomBinderRepository customBinders,
    IRatingRepository ratings) : Controller
{
    private const string JustRated = "JustRated";

    [GeneratedRegex("^[a-z0-9-]{3,40}$")]
    private static partial Regex SlugPattern();

    [AllowAnonymous]
    [HttpGet("b/{slug}")]
    public async Task<IActionResult> Index(string slug, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug)) return NotFound();
        var shared = await catalog.OpenSharedAsync(slug, countView: TempData[JustRated] is null, cancellationToken);
        if (shared is null) return NotFound();

        var set = await catalog.GetSetAsync(shared.Value.SetId, cancellationToken);
        if (set is null) return NotFound();

        Response.Headers["X-Robots-Tag"] = "noindex, noai, noimageai";
        return View(new BinderViewModel
        {
            Set = set,
            Slots = await catalog.GetBinderAsync(set.Id, shared.Value.OwnerId, cancellationToken),
            Share = new BinderShare(slug, true, shared.Value.Views),
            OwnerName = await users.GetPublicNameAsync(shared.Value.OwnerId, cancellationToken) ?? "Colecionador",
            Rating = await ratings.GetSummaryAsync(BinderKind.Set, slug, User.GetUserId(), shared.Value.OwnerId, cancellationToken),
            ViewerOwned = await ViewerOwnedAsync(shared.Value.OwnerId, cancellationToken),
            Editable = false
        });
    }

    [AllowAnonymous]
    [HttpGet("f/{slug}")]
    public async Task<IActionResult> Personalizado(string slug, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug)) return NotFound();
        var binder = await customBinders.OpenPublicAsync(slug, countView: TempData[JustRated] is null, cancellationToken);
        if (binder is null) return NotFound();

        Response.Headers["X-Robots-Tag"] = "noindex, noai, noimageai";
        return View(new CustomBinderViewModel
        {
            Binder = binder,
            Slots = await customBinders.GetCardsAsync(binder.Id, binder.OwnerId, cancellationToken),
            OwnerName = await users.GetPublicNameAsync(binder.OwnerId, cancellationToken) ?? "Colecionador",
            Rating = await ratings.GetSummaryAsync(BinderKind.Custom, slug, User.GetUserId(), binder.OwnerId, cancellationToken),
            ViewerOwned = await ViewerOwnedAsync(binder.OwnerId, cancellationToken),
            Editable = false
        });
    }

    /// <summary>Cartas de quem está vendo (logado e não é o dono), para destacar as que ele já tem.</summary>
    private async Task<IReadOnlyDictionary<string, int>?> ViewerOwnedAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        if (User.GetUserId() is not { } viewer || viewer == ownerId) return null;
        return (await catalog.GetOwnedCardsAsync(viewer, cancellationToken))
            .Where(o => o.Quantity > 0).ToDictionary(o => o.Card.Id, o => o.Quantity);
    }

    /// <summary>Nota de 1 a 5 (só logado; uma por pessoa, pode trocar; não vale no próprio fichário).</summary>
    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    [HttpPost("b/{slug}/avaliar")]
    public Task<IActionResult> AvaliarColecao(string slug, int stars, CancellationToken cancellationToken) =>
        RateAsync(BinderKind.Set, slug, stars, cancellationToken);

    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    [HttpPost("f/{slug}/avaliar")]
    public Task<IActionResult> AvaliarPersonalizado(string slug, int stars, CancellationToken cancellationToken) =>
        RateAsync(BinderKind.Custom, slug, stars, cancellationToken);

    private async Task<IActionResult> RateAsync(string kind, string slug, int stars, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug) || stars is < 1 or > 5) return BadRequest();
        var result = await ratings.RateAsync(kind, slug, User.GetUserId()!.Value, stars, cancellationToken);
        if (result == RateResult.NotFound) return NotFound();

        TempData[JustRated] = true;
        TempData["Flash"] = result == RateResult.OwnBinder
            ? "Você não pode avaliar o próprio fichário."
            : $"Obrigado! Sua nota: {stars} {(stars == 1 ? "estrela" : "estrelas")}.";
        return LocalRedirect(BinderKind.PathPrefix(kind) + slug);
    }
}
