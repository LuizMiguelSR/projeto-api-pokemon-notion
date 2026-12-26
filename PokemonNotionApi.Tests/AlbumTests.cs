using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PokemonNotionApi.Data;
using PokemonNotionApi.Models;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Tests;

/// <summary>O álbum aberto do início e a cor das capas.</summary>
public sealed class AlbumTests
{
    private static BinderSlot Slot(int number, bool owned)
    {
        var card = new Card($"t-{number}", "t", number.ToString("000"), $"Carta {number}", null, null, null, null, null, null, null, null);
        return new BinderSlot(card, owned ? new OwnedCard(card, 1, 0, 0) : null);
    }

    [Fact]
    public void Abre_nas_paginas_mais_cheias_que_ainda_tem_espaco()
    {
        // Páginas 1 e 2 completas, 3 e 4 com um espaço, 5 e 6 vazias, 7 com uma carta só.
        var slots = Enumerable.Range(1, 55).Select(n => Slot(n, n <= 35 || n == 55)).ToList();

        var (first, open) = new HomeViewModel { MainSlots = slots }.OpenSpread();

        Assert.Equal(3, first);
        Assert.Equal(18, open.Count);
        Assert.Equal("019", open[0].Card.Number);
    }

    [Fact]
    public void Album_completo_ou_sem_cartas_tambem_abre()
    {
        Assert.Equal(1, new HomeViewModel { MainSlots = [.. Enumerable.Range(1, 36).Select(n => Slot(n, true))] }.OpenSpread().FirstPage);
        Assert.Empty(new HomeViewModel().OpenSpread().Slots);
    }

    [Fact]
    public void Cor_do_album_e_sempre_a_mesma_e_varia_entre_albuns()
    {
        string[] ids = ["sv03.5", "sv04", "sv04.5", "sv08.5", "sv10", "swsh4", "sm3", "xy12"];
        Assert.Equal(ids.Select(AlbumColor.For), ids.Select(AlbumColor.For));
        Assert.All(ids, id => Assert.StartsWith("c-", AlbumColor.For(id)));
        Assert.True(ids.Select(AlbumColor.For).Distinct().Count() >= 4);
    }
}

[Collection(SiteCollection.Name)]
[Trait("Category", "Integracao")]
public sealed class CapaDoFicharioTests(SiteFixture site)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Capa_usa_as_tres_primeiras_cartas_com_imagem()
    {
        var catalog = site.Services.GetRequiredService<ICatalogRepository>();
        var binders = site.Services.GetRequiredService<ICustomBinderRepository>();
        var ratings = site.Services.GetRequiredService<IRatingRepository>();
        await catalog.UpsertSetAsync(new CardSet("capa1", "Capa", "Teste", null, 5, 5, null, null), Ct);
        // A primeira carta não tem imagem.
        await catalog.UpsertCardsAsync(Enumerable.Range(1, 5).Select(n => (new Card($"capa1-{n}", "capa1", $"{n}", $"Carta {n}", null, null,
            n == 1 ? null : $"https://assets.tcgdex.net/{n}.webp", null, null, null, null, null), n)), Ct);
        var ana = await site.SignInAsync("Ana");
        var id = (await binders.CreateAsync(ana.Account.Id, "Capa", null, Ct))!.Value;
        foreach (var n in new[] { 1, 4, 2, 5, 3 })
        {
            await catalog.SetQuantitiesAsync(ana.Account.Id, $"capa1-{n}", 1, 0, 0, Ct);
            Assert.Equal(AddToBinderResult.Added, await binders.AddCardAsync(id, ana.Account.Id, $"capa1-{n}", Ct));
        }

        string[] expected = ["https://assets.tcgdex.net/4.webp", "https://assets.tcgdex.net/2.webp", "https://assets.tcgdex.net/5.webp"];
        var binder = (await binders.SetPublicAsync(id, ana.Account.Id, true, Ct))!;
        Assert.Equal(expected, binder.Covers);
        Assert.Equal(expected, Assert.Single(await ratings.GetTopAsync(24, Ct), b => b.Slug == binder.Slug).Covers);

        // Telas que dependem de quem está olhando.
        Assert.Contains("Faltam", await PageAsync(ana, "/colecoes/capa1"));
        Assert.Contains("Você completou Capa", await PageAsync(ana, "/"));
        var bia = await site.SignInAsync("Bia");
        await catalog.SetQuantitiesAsync(bia.Account.Id, "capa1-2", 1, 0, 0, Ct);
        var shared = await PageAsync(bia, $"/f/{binder.Slug}");
        Assert.Contains("Você também tem 1 destas cartas", shared);
        Assert.Contains("Propor troca", shared);
        Assert.Contains("Denunciar fichário", shared);
        Assert.DoesNotContain("Propor troca", await PageAsync(ana, $"/f/{binder.Slug}"));
    }

    private static async Task<string> PageAsync(Member member, string path) =>
        WebUtility.HtmlDecode(await member.Client.GetStringAsync(path, Ct));
}
