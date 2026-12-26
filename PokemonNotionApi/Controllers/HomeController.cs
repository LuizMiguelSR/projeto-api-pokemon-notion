using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[AllowAnonymous]
public sealed class HomeController(ICatalogRepository catalog, IUserRepository users, IRatingRepository ratings) : Controller
{
    [HttpGet("/")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        // Ranking dos fichários compartilhados (coleção e personalizados) pela nota em estrelas.
        var topRated = new List<(Models.RankedBinder, string)>();
        foreach (var binder in await ratings.GetTopAsync(8, cancellationToken))
            topRated.Add((binder, await users.GetPublicNameAsync(binder.OwnerId, cancellationToken) ?? "Colecionador"));

        if (userId is null)
            return View(new HomeViewModel { TopRated = topRated });

        var owned = await catalog.GetOwnedCardsAsync(userId.Value, cancellationToken);
        var sets = await catalog.GetSetProgressAsync(userId, cancellationToken);
        var main = sets.Where(s => s.Owned > 0).OrderBy(s => s.Owned >= s.Set.Total).ThenByDescending(s => s.Owned).FirstOrDefault();
        return View(new HomeViewModel
        {
            IsSignedIn = true,
            MainSet = main,
            MainSlots = main is null ? [] : await catalog.GetBinderAsync(main.Set.Id, userId, cancellationToken),
            Sets = sets.OrderByDescending(s => s.Owned).ToList(),
            TopRated = topRated,
            TotalOwned = owned.Sum(o => o.Quantity),
            TotalValue = owned.Sum(o => o.Value),
            TopCards = owned.Where(o => o.Card.ImageUrl is not null)
                .OrderByDescending(o => new[] { o.Card.PriceNormal, o.Card.PriceFoil, o.Card.PriceReverse }.Max() ?? 0)
                .Take(7).ToList()
        });
    }

    [HttpGet("/regras")]
    public IActionResult Regras() => View();
}
