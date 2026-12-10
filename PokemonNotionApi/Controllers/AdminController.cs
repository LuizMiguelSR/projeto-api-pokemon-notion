using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Services;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[Authorize(Policy = ServiceCollectionExtensions.AdminPolicy)]
[Route("admin")]
public sealed class AdminController(
    IUserRepository users,
    ICatalogRepository catalog,
    BackgroundJobService jobs,
    ObsidianCardImportService obsidianImport,
    IMemoryCache cache,
    SessionService sessions,
    ISessionRepository sessionStore,
    SeasonalThemeService themes,
    IReportRepository reports,
    Infrastructure.Realtime.LiveNotifier live,
    IConfiguration configuration) : Controller
{
    private const string ImportJob = "import-set";
    private const string PricesJob = "update-prices";
    private const string ObsidianJob = ObsidianCardImportService.JobName;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var stats = await catalog.GetStatsAsync(cancellationToken);
        return View(new AdminDashboardViewModel
        {
            Users = await users.ListAsync(cancellationToken),
            Sets = await catalog.GetSetProgressAsync(null, cancellationToken),
            Jobs = jobs.Recent(8),
            TotalCards = stats.Cards,
            PublicBinders = stats.PublicBinders,
            CurrentUserId = User.GetUserId()!.Value,
            ObsidianImportEnabled = obsidianImport.IsConfigured,
            ThemeSetting = await themes.GetSettingAsync(cancellationToken),
            OpenReports = await reports.OpenCountAsync(cancellationToken),
            ThemeToday = SeasonalThemeService.ForDate(SeasonalThemeService.Today())
        });
    }

    [HttpGet("usuarios/{id:guid}")]
    public async Task<IActionResult> Usuario(Guid id, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(id, cancellationToken);
        if (user is null) return NotFound();

        var sets = (await catalog.GetSetProgressAsync(id, cancellationToken)).ToDictionary(s => s.Set.Id, s => s.Set);
        var cards = await catalog.GetOwnedCardsAsync(id, cancellationToken);
        return View(new AdminUserViewModel
        {
            Sessions = await sessionStore.ListActiveAsync(id, cancellationToken),
            ProtectedReason = await ProtectedReasonAsync(id, cancellationToken),
            User = user,
            BySet = cards.Where(c => sets.ContainsKey(c.Card.SetId))
                .GroupBy(c => sets[c.Card.SetId]).OrderByDescending(g => g.Count()).ToList()
        });
    }

    /// <summary>Banir (bloquear o acesso e derrubar as sessões na hora) ou desbanir.</summary>
    [HttpPost("usuarios/{id:guid}/status")]
    public async Task<IActionResult> AlterarStatus(Guid id, bool active, CancellationToken cancellationToken)
    {
        if (await ProtectedReasonAsync(id, cancellationToken) is { } reason)
        {
            TempData["Flash"] = $"Não dá para banir {reason}.";
            return RedirectToAction(nameof(Index));
        }

        var ended = active ? await UnbanAsync(id, cancellationToken) : await BanAsync(id, "banido", cancellationToken);
        TempData["Flash"] = active
            ? "Usuário desbanido. Ele já pode entrar de novo."
            : $"Usuário banido: {ended} {(ended == 1 ? "sessão encerrada" : "sessões encerradas")}, fichários públicos ocultos e convites dele cancelados.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Exclui a conta e tudo dela. Para voltar, a pessoa precisaria de um convite novo.</summary>
    [HttpPost("usuarios/{id:guid}/excluir")]
    public async Task<IActionResult> Excluir(Guid id, CancellationToken cancellationToken)
    {
        if (await ProtectedReasonAsync(id, cancellationToken) is { } reason)
        {
            TempData["Flash"] = $"Não dá para excluir {reason}.";
            return RedirectToAction(nameof(Usuario), new { id });
        }

        var name = (await users.GetAsync(id, cancellationToken))?.DisplayName ?? "Usuário";
        await sessions.RevokeAllAsync(id, null, cancellationToken);
        var deleted = await users.DeleteAsync(id, cancellationToken);
        cache.Remove($"access:{id}");
        TempData["Flash"] = deleted
            ? $"{name} foi excluído, com cartas, fichários, avaliações e convites."
            : "Usuário não encontrado.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("usuarios/{id:guid}/sessoes/encerrar")]
    public async Task<IActionResult> EncerrarSessoes(Guid id, CancellationToken cancellationToken)
    {
        var except = id == User.GetUserId() ? SessionService.CurrentSessionId(User) : null;
        var ended = await sessions.RevokeAllAsync(id, except, cancellationToken);
        TempData["Flash"] = $"{ended} {(ended == 1 ? "sessão encerrada" : "sessões encerradas")}.";
        return RedirectToAction(nameof(Usuario), new { id });
    }

    [HttpGet("denuncias")]
    public async Task<IActionResult> Denuncias(bool todas, CancellationToken cancellationToken) =>
        View(new ReportsViewModel { Reports = await reports.ListAsync(!todas, cancellationToken), ShowAll = todas });

    /// <summary>Decide a denúncia: banir o autor (fecha todas as denúncias abertas contra ele), resolver sem ação ou descartar.</summary>
    [HttpPost("denuncias/{id:long}")]
    public async Task<IActionResult> DecidirDenuncia(long id, string? acao, CancellationToken cancellationToken)
    {
        var adminId = User.GetUserId()!.Value;
        switch (acao)
        {
            case "banir":
                var reported = await reports.GetOpenReportedUserAsync(id, cancellationToken);
                if (reported is null) return NotFound();
                if (await ProtectedReasonAsync(reported.Value, cancellationToken) is { } reason)
                {
                    TempData["Flash"] = $"Não dá para banir {reason}. Resolva ou descarte a denúncia.";
                    break;
                }
                await reports.ResolveAsync(id, adminId, "banido", cancellationToken);
                var ended = await BanAsync(reported.Value, "banido", cancellationToken);
                TempData["Flash"] = $"Conta banida ({ended} {(ended == 1 ? "sessão encerrada" : "sessões encerradas")}); denúncias abertas contra ela foram fechadas.";
                break;
            case "resolvida":
            case "descartada":
                if (await reports.ResolveAsync(id, adminId, acao, cancellationToken) is null) return NotFound();
                TempData["Flash"] = acao == "resolvida" ? "Denúncia resolvida sem banimento." : "Denúncia descartada.";
                break;
            default:
                return BadRequest();
        }
        await live.ReportsChangedAsync(reports, CancellationToken.None);
        return RedirectToAction(nameof(Denuncias));
    }

    private async Task<int> BanAsync(Guid userId, string resolution, CancellationToken cancellationToken)
    {
        await users.SetActiveAsync(userId, false, cancellationToken);
        cache.Remove($"access:{userId}");
        await reports.ResolveAllForUserAsync(userId, User.GetUserId()!.Value, resolution, cancellationToken);
        return await sessions.RevokeAllAsync(userId, null, cancellationToken);
    }

    private async Task<int> UnbanAsync(Guid userId, CancellationToken cancellationToken)
    {
        await users.SetActiveAsync(userId, true, cancellationToken);
        cache.Remove($"access:{userId}");
        return 0;
    }

    [HttpPost("tema")]
    public async Task<IActionResult> Tema(string? value, CancellationToken cancellationToken)
    {
        TempData["Flash"] = await themes.SetSettingAsync(value ?? "", cancellationToken)
            ? value switch
            {
                SeasonalThemeService.Auto => "Tema automático pelo calendário.",
                SeasonalThemeService.None => "Temas desligados.",
                _ => $"Tema fixo: {SeasonalThemeService.Find(value)!.Name}."
            }
            : "Tema inválido.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Contas que não podem ser banidas nem excluídas: a própria e a dona (e-mail de admin da configuração).</summary>
    private async Task<string?> ProtectedReasonAsync(Guid id, CancellationToken cancellationToken)
    {
        if (id == User.GetUserId()) return "a própria conta";
        var email = await users.GetEmailAsync(id, cancellationToken);
        return email is not null && ServiceCollectionExtensions.OwnerEmails(configuration).Contains(email)
            ? "a conta dona do site"
            : null;
    }

    [HttpPost("colecoes/importar")]
    public IActionResult Importar(string setId)
    {
        setId = (setId ?? string.Empty).Trim().ToLowerInvariant();
        if (!TcgDexImportService.SetIdPattern().IsMatch(setId))
        {
            TempData["Flash"] = "Código inválido. Use o id da TCGdex, como sv03.5 (lista em api.tcgdex.net/v2/pt/sets).";
            return RedirectToAction(nameof(Index));
        }
        if (jobs.Running(ImportJob) is not null)
        {
            TempData["Flash"] = "Já existe uma importação em andamento.";
            return RedirectToAction(nameof(Index));
        }

        jobs.Start(ImportJob, (services, progress, ct) =>
            services.GetRequiredService<TcgDexImportService>().ImportSetAsync(setId, progress, ct));
        TempData["Flash"] = $"Importação de {setId} iniciada.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Importa as cartas das notas do cofre para a coleção de quem clicou.</summary>
    [HttpPost("obsidian/importar")]
    public IActionResult ImportarObsidian()
    {
        if (!obsidianImport.IsConfigured)
        {
            TempData["Flash"] = "Configure ObsidianImport:CardsDirectory para importar do cofre.";
            return RedirectToAction(nameof(Index));
        }
        if (jobs.Running(ObsidianJob) is not null)
        {
            TempData["Flash"] = "A importação do Obsidian já está rodando.";
            return RedirectToAction(nameof(Index));
        }

        var userId = User.GetUserId()!.Value;
        jobs.Start(ObsidianJob, (services, progress, ct) =>
            services.GetRequiredService<ObsidianCardImportService>().ImportAsync(userId, progress, ct));
        TempData["Flash"] = "Importando suas cartas do Obsidian. As cartas aparecem em Minhas cartas ao terminar.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("precos/atualizar")]
    public IActionResult AtualizarPrecos()
    {
        if (jobs.Running(PricesJob) is null)
        {
            jobs.Start(PricesJob, async (services, progress, ct) =>
                await services.GetRequiredService<PriceUpdateService>().UpdateAllAsync(progress, ct));
            TempData["Flash"] = "Atualização de preços iniciada.";
        }
        else
        {
            TempData["Flash"] = "A atualização de preços já está rodando.";
        }
        return RedirectToAction(nameof(Index));
    }
}
