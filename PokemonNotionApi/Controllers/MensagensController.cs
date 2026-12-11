using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Models;
using PokemonNotionApi.Services;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

/// <summary>Mensagens entre colecionadores (com cartas marcadas) e denúncias.</summary>
[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
public sealed partial class MensagensController(
    IMessageRepository messages,
    IReportRepository reports,
    IUserRepository users,
    ICatalogRepository catalog,
    ICustomBinderRepository customBinders,
    Infrastructure.Realtime.LiveNotifier live) : Controller
{
    [GeneratedRegex("^[a-z0-9-]{3,40}$")]
    private static partial Regex SlugPattern();

    public static string UnreadCacheKey(Guid userId) => Infrastructure.Realtime.LiveNotifier.UnreadCacheKey(userId);

    [HttpGet("mensagens")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await messages.ListConversationsAsync(User.GetUserId()!.Value, cancellationToken));

    [HttpGet("mensagens/{id:guid}")]
    public async Task<IActionResult> Conversa(Guid id, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var thread = await messages.OpenAsync(id, userId, cancellationToken);
        if (thread is null) return NotFound();
        await live.ConversationReadAsync(id, userId, thread.Value.OtherUserId, CancellationToken.None);

        var other = await users.GetAsync(thread.Value.OtherUserId, cancellationToken);
        return View(new ConversationViewModel
        {
            ConversationId = id,
            CurrentUserId = userId,
            OtherName = await users.GetPublicNameAsync(thread.Value.OtherUserId, cancellationToken) ?? "Conta excluída",
            OtherActive = other?.Active == true,
            Messages = thread.Value.Messages,
            Conversations = await messages.ListConversationsAsync(userId, cancellationToken)
        });
    }

    [HttpPost("mensagens/{id:guid}")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> Responder(Guid id, string? body, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var other = await messages.GetOtherParticipantAsync(id, userId, cancellationToken);
        if (other is null) return NotFound();
        await SendAsync(userId, other.Value, body, [], null, null, cancellationToken);
        return RedirectToAction(nameof(Conversa), new { id });
    }

    /// <summary>Mensagem para o dono de um fichário compartilhado, marcando cartas dele.</summary>
    [HttpPost("b/{slug}/mensagem")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public Task<IActionResult> MensagemColecao(string slug, string? body, List<string>? cardIds, CancellationToken cancellationToken) =>
        FromBinderAsync(BinderKind.Set, slug, body, cardIds, cancellationToken);

    [HttpPost("f/{slug}/mensagem")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public Task<IActionResult> MensagemPersonalizado(string slug, string? body, List<string>? cardIds, CancellationToken cancellationToken) =>
        FromBinderAsync(BinderKind.Custom, slug, body, cardIds, cancellationToken);

    private async Task<IActionResult> FromBinderAsync(
        string kind, string slug, string? body, List<string>? cardIds, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug)) return NotFound();
        var owner = await BinderOwnerAsync(kind, slug, cancellationToken);
        if (owner is null) return NotFound();
        var back = BinderKind.PathPrefix(kind) + slug;

        var cards = (cardIds ?? []).Where(c => CartasController.CardIdPattern().IsMatch(c))
            .Distinct().Take(IMessageRepository.MaxCards).ToList();
        var conversation = await SendAsync(User.GetUserId()!.Value, owner.Value, body, cards, kind, slug, cancellationToken);
        return conversation is { } id ? RedirectToAction(nameof(Conversa), new { id }) : LocalRedirect(back);
    }

    [HttpPost("mensagens/denunciar/{messageId:long}")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public async Task<IActionResult> DenunciarMensagem(long messageId, Guid conversationId, string? reason, string? details,
        CancellationToken cancellationToken)
    {
        if (!ValidReport(reason, details)) return RedirectToAction(nameof(Conversa), new { id = conversationId });
        var result = await reports.ReportMessageAsync(User.GetUserId()!.Value, messageId, reason!, Clean(details), cancellationToken);
        if (result == ReportResult.Created) await live.ReportsChangedAsync(reports, CancellationToken.None);
        TempData["Flash"] = ReportFlash(result);
        return RedirectToAction(nameof(Conversa), new { id = conversationId });
    }

    [HttpPost("b/{slug}/denunciar")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public Task<IActionResult> DenunciarColecao(string slug, string? reason, string? details, CancellationToken cancellationToken) =>
        ReportBinderAsync(BinderKind.Set, slug, reason, details, cancellationToken);

    [HttpPost("f/{slug}/denunciar")]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    public Task<IActionResult> DenunciarPersonalizado(string slug, string? reason, string? details, CancellationToken cancellationToken) =>
        ReportBinderAsync(BinderKind.Custom, slug, reason, details, cancellationToken);

    private async Task<IActionResult> ReportBinderAsync(
        string kind, string slug, string? reason, string? details, CancellationToken cancellationToken)
    {
        if (!SlugPattern().IsMatch(slug)) return NotFound();
        var back = BinderKind.PathPrefix(kind) + slug;
        if (!ValidReport(reason, details)) return LocalRedirect(back);
        var result = await reports.ReportBinderAsync(User.GetUserId()!.Value, kind, slug, reason!, Clean(details), cancellationToken);
        if (result == ReportResult.NotFound) return NotFound();
        if (result == ReportResult.Created) await live.ReportsChangedAsync(reports, CancellationToken.None);
        TempData["Flash"] = ReportFlash(result);
        TempData["JustRated"] = true; // não conta como nova visita
        return LocalRedirect(back);
    }

    private async Task<Guid?> SendAsync(Guid senderId, Guid recipientId, string? body, IReadOnlyCollection<string> cards,
        string? kind, string? slug, CancellationToken cancellationToken)
    {
        var text = (body ?? "").Trim().Replace("\r\n", "\n");
        if (text.Length is 0 or > IMessageRepository.MaxBodyLength || text.Any(c => char.IsControl(c) && c != '\n'))
        {
            TempData["Flash"] = $"Escreva uma mensagem de até {IMessageRepository.MaxBodyLength} caracteres.";
            return null;
        }
        if (ProfanityFilter.ContainsProfanity(text))
        {
            TempData["Flash"] = "Sua mensagem tem palavrões ou ofensas e não foi enviada. Veja as regras do site.";
            return null;
        }

        var (result, conversationId, sent) = await messages.SendAsync(senderId, recipientId, text, cards, kind, slug, cancellationToken);
        if (result == SendResult.Sent && conversationId is { } conv && sent is not null)
            await live.MessageSentAsync(conv, senderId, recipientId, sent, CancellationToken.None);
        TempData["Flash"] = result switch
        {
            SendResult.Sent => "Mensagem enviada.",
            SendResult.RateLimited => $"Você mandou muitas mensagens na última hora (limite {IMessageRepository.MaxPerHour}). Espere um pouco.",
            SendResult.RecipientUnavailable => "Essa pessoa não pode receber mensagens no momento.",
            _ => "Você não pode mandar mensagem para essa conta."
        };
        return result == SendResult.Sent ? conversationId : null;
    }

    private async Task<Guid?> BinderOwnerAsync(string kind, string slug, CancellationToken cancellationToken)
    {
        if (kind == BinderKind.Set)
            return (await catalog.OpenSharedAsync(slug, countView: false, cancellationToken))?.OwnerId;
        return (await customBinders.OpenPublicAsync(slug, countView: false, cancellationToken))?.OwnerId;
    }

    private bool ValidReport(string? reason, string? details)
    {
        if (reason is not null && ReportReasons.All.ContainsKey(reason) && (details?.Length ?? 0) <= 500) return true;
        TempData["Flash"] = "Escolha um motivo para a denúncia (detalhes até 500 caracteres).";
        return false;
    }

    private static string? Clean(string? details) =>
        string.IsNullOrWhiteSpace(details) ? null : new string(details.Trim().Where(c => !char.IsControl(c) || c == '\n').ToArray());

    private static string ReportFlash(ReportResult result) => result switch
    {
        ReportResult.Created => "Denúncia enviada. A administração vai avaliar e, se for o caso, banir a conta.",
        ReportResult.AlreadyReported => "Você já denunciou isso; a denúncia está em avaliação.",
        ReportResult.Self => "Você não pode denunciar o próprio fichário.",
        _ => "Não encontramos o que você quis denunciar."
    };
}
