using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Tests;

[Collection(SiteCollection.Name)]
[Trait("Category", "Integracao")]
public sealed class SegurancaTests(SiteFixture site)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private ICustomBinderRepository Binders => site.Services.GetRequiredService<ICustomBinderRepository>();
    private IInviteRepository Invites => site.Services.GetRequiredService<IInviteRepository>();
    private IUserRepository Users => site.Services.GetRequiredService<IUserRepository>();

    [Theory]
    [InlineData("/colecoes")]
    [InlineData("/ficharios")]
    [InlineData("/mensagens")]
    [InlineData("/convites")]
    [InlineData("/conta/sessoes")]
    [InlineData("/admin")]
    public async Task Anonimo_vai_para_o_login(string path)
    {
        var response = await site.Visit().Client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/entrar", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Anonimo_na_api_recebe_401()
    {
        var response = await site.Visit().Client.PostAsJsonAsync("/api/me/cards/sv01-1", new { normal = 1, foil = 0, reverse = 0 }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Membro_ve_as_proprias_paginas()
    {
        var ana = await site.SignInAsync("Ana");

        Assert.Equal(HttpStatusCode.OK, (await ana.Client.GetAsync("/ficharios", Ct)).StatusCode);
    }

    [Fact]
    public async Task Membro_nao_entra_no_admin()
    {
        var ana = await site.SignInAsync("Ana");
        var bia = await site.SignInAsync("Bia");

        var page = await ana.Client.GetAsync("/admin", Ct);
        var delete = await ana.PostAsync($"/admin/usuarios/{bia.Account.Id}/excluir");

        Assert.Equal("/acesso-negado", page.Headers.Location!.AbsolutePath);
        Assert.Equal("/acesso-negado", delete.Headers.Location!.AbsolutePath);
        Assert.NotNull(await Users.GetAsync(bia.Account.Id, Ct));
    }

    [Fact]
    public async Task Admin_entra_no_admin()
    {
        var dono = await site.SignInAsync("Dono 2", admin: true);

        Assert.Equal(HttpStatusCode.OK, (await dono.Client.GetAsync("/admin", Ct)).StatusCode);
    }

    [Fact]
    public async Task Fichario_de_outra_pessoa_responde_404_e_nao_muda()
    {
        var ana = await site.SignInAsync("Ana");
        var bia = await site.SignInAsync("Bia");
        var id = (await Binders.CreateAsync(ana.Account.Id, "Da Ana", null, Ct))!.Value;

        Assert.Equal(HttpStatusCode.NotFound, (await bia.Client.GetAsync($"/ficharios/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bia.PostAsync($"/ficharios/{id}/editar", ("name", "Da Bia"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bia.PostAsync($"/ficharios/{id}/excluir")).StatusCode);

        using var share = new HttpRequestMessage(HttpMethod.Post, $"/api/me/ficharios/{id}/share") { Content = JsonContent.Create(new { isPublic = true }) };
        share.Headers.Add("RequestVerificationToken", await bia.TokenAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await bia.Client.SendAsync(share, Ct)).StatusCode);

        var binder = await Binders.GetAsync(id, ana.Account.Id, Ct);
        Assert.Equal("Da Ana", binder!.Name);
        Assert.False(binder.IsPublic);
    }

    [Fact]
    public async Task Conversa_so_abre_para_quem_participa()
    {
        var ana = await site.SignInAsync("Ana");
        var bia = await site.SignInAsync("Bia");
        var caio = await site.SignInAsync("Caio");
        var (result, conversation, _) = await site.Services.GetRequiredService<IMessageRepository>()
            .SendAsync(ana.Account.Id, bia.Account.Id, "segredo da conversa", [], null, null, Ct);
        Assert.Equal(SendResult.Sent, result);

        Assert.Contains("segredo da conversa", await bia.Client.GetStringAsync($"/mensagens/{conversation}", Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await caio.Client.GetAsync($"/mensagens/{conversation}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await caio.PostAsync($"/mensagens/{conversation}", ("body", "oi"))).StatusCode);
    }

    [Fact]
    public async Task Sessao_de_outra_pessoa_nao_pode_ser_encerrada()
    {
        var ana = await site.SignInAsync("Ana");
        var bia = await site.SignInAsync("Bia");
        var session = Assert.Single(await site.Services.GetRequiredService<ISessionRepository>().ListActiveAsync(ana.Account.Id, Ct));

        await bia.PostAsync($"/conta/sessoes/{session.Id}/encerrar");

        Assert.Equal(HttpStatusCode.OK, (await ana.Client.GetAsync("/ficharios", Ct)).StatusCode);
    }

    [Fact]
    public async Task Post_sem_token_antiforgery_e_recusado()
    {
        var ana = await site.SignInAsync("Ana");

        var form = await ana.Client.PostAsync("/ficharios", new FormUrlEncodedContent([KeyValuePair.Create("name", "Forjado")]), Ct);
        var json = await ana.Client.PostAsJsonAsync("/api/me/cards/sv01-1", new { normal = 1, foil = 0, reverse = 0 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, form.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, json.StatusCode);
        Assert.Empty(await Binders.ListAsync(ana.Account.Id, Ct));
    }

    [Fact]
    public async Task Token_antiforgery_de_outra_pessoa_nao_serve()
    {
        var ana = await site.SignInAsync("Ana");
        var bia = await site.SignInAsync("Bia");
        await ana.TokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ficharios") { Content = new FormUrlEncodedContent([KeyValuePair.Create("name", "Forjado")]) };
        request.Headers.Add("RequestVerificationToken", await bia.TokenAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await ana.Client.SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Sair_invalida_o_cookie_mesmo_copiado()
    {
        var ana = await site.SignInAsync("Ana");
        var copy = site.Visit();
        copy.Cookies.Add(ana.Cookies.GetAllCookies());
        Assert.Equal(HttpStatusCode.OK, (await copy.Client.GetAsync("/ficharios", Ct)).StatusCode);

        await ana.PostAsync("/auth/logout");

        Assert.Equal(HttpStatusCode.Redirect, (await copy.Client.GetAsync("/ficharios", Ct)).StatusCode);
    }

    [Fact]
    public async Task Conta_nova_sem_convite_nao_entra()
    {
        var result = await Users.SignInFromGoogleAsync("sem-convite", "sem@exemplo.test", "Sem", false, null, Ct);

        Assert.Equal(SignInStatus.InviteRequired, result.Status);
    }

    [Fact]
    public async Task Convite_vale_uma_vez_so()
    {
        var ana = await site.SignInAsync("Ana");
        var code = await Invites.CreateAsync(ana.Account.Id, Ct);

        var first = await Users.SignInFromGoogleAsync($"1-{code}", $"1-{code}@exemplo.test", "Primeira", false, code, Ct);
        var second = await Users.SignInFromGoogleAsync($"2-{code}", $"2-{code}@exemplo.test", "Segunda", false, code, Ct);

        Assert.Equal(SignInStatus.Ok, first.Status);
        Assert.Equal(SignInStatus.InviteInvalid, second.Status);
    }

    [Fact]
    public async Task Convite_vale_uma_vez_so_mesmo_ao_mesmo_tempo()
    {
        var ana = await site.SignInAsync("Ana");
        var code = await Invites.CreateAsync(ana.Account.Id, Ct);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            Users.SignInFromGoogleAsync($"corrida-{i}-{code}", $"corrida{i}-{code}@exemplo.test", "Corrida", false, code, Ct)));

        Assert.Single(results, r => r.Status == SignInStatus.Ok);
    }

    [Fact]
    public async Task Limite_de_gravacao_e_por_usuario_e_nao_por_ip()
    {
        const string sameHouse = "198.51.100.7";
        var ana = await site.SignInAsync("Ana", ip: sameHouse);
        var bia = await site.SignInAsync("Bia", ip: sameHouse);

        // Sem token a gravação é recusada (400), mas conta no limite, que vem antes.
        var last = HttpStatusCode.OK;
        for (var i = 0; i < 121; i++)
            last = (await ana.Client.PostAsync("/ficharios", null, Ct)).StatusCode;

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
        Assert.Equal(HttpStatusCode.BadRequest, (await bia.Client.PostAsync("/ficharios", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Limite_geral_por_ip_vale_ate_na_volta_do_google()
    {
        var visitor = site.Visit("198.51.100.8");
        for (var i = 0; i < 300; i++) await visitor.Client.GetAsync("/caminho-que-nao-existe", Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await visitor.Client.GetAsync("/signin-google", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/b/qualquer-um/avaliar")]
    [InlineData("/f/qualquer-um/avaliar")]
    public async Task Avaliar_exige_login(string path)
    {
        var response = await site.Visit().PostAsync(path, ("stars", "5"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/entrar", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Endereco_desconhecido_e_recusado()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health") { Headers = { Host = "mal.test" } };

        Assert.Equal(HttpStatusCode.BadRequest, (await site.Visit().Client.SendAsync(request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await site.Visit().Client.GetAsync("/health", Ct)).StatusCode);
    }

    [Fact]
    public async Task Convite_vencido_nao_vale()
    {
        var ana = await site.SignInAsync("Ana");
        var code = await Invites.CreateAsync(ana.Account.Id, Ct);
        await site.ExecuteAsync("UPDATE invites SET expires_at = @past WHERE created_by = @user;",
            ("@past", DateTime.UtcNow.AddMinutes(-1)), ("@user", ana.Account.Id.ToString()));

        var result = await Users.SignInFromGoogleAsync("vencido", "vencido@exemplo.test", "Vencido", false, code, Ct);

        Assert.Equal(SignInStatus.InviteInvalid, result.Status);
    }

    [Fact]
    public async Task Conta_bloqueada_perde_o_acesso()
    {
        var ana = await site.SignInAsync("Ana");
        await Users.SetActiveAsync(ana.Account.Id, false, Ct);

        Assert.Equal(HttpStatusCode.Redirect, (await ana.Client.GetAsync("/ficharios", Ct)).StatusCode);
    }

    [Fact]
    public async Task Fichario_publico_nao_mostra_email_nem_id_do_dono()
    {
        var ana = await site.SignInAsync("Ana Souza");
        var id = (await Binders.CreateAsync(ana.Account.Id, "Trocas", null, Ct))!.Value;
        var hidden = (await Binders.GetAsync(id, ana.Account.Id, Ct))!.Slug;
        Assert.Equal(HttpStatusCode.NotFound, (await site.Visit().Client.GetAsync($"/f/{hidden}", Ct)).StatusCode);

        var binder = await Binders.SetPublicAsync(id, ana.Account.Id, true, Ct);
        var html = await site.Visit().Client.GetStringAsync($"/f/{binder!.Slug}", Ct);

        Assert.Contains("Trocas", html);
        Assert.DoesNotContain(ana.Account.Email, html);
        Assert.DoesNotContain(ana.Account.Id.ToString(), html);
    }

    [Fact]
    public async Task Texto_do_usuario_sai_codificado()
    {
        var ana = await site.SignInAsync("Ana");
        var id = (await Binders.CreateAsync(ana.Account.Id, "<img src=x onerror=alert(1)>", null, Ct))!.Value;

        var html = await ana.Client.GetStringAsync($"/ficharios/{id}", Ct);

        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;img src=x", html);
    }

    [Fact]
    public async Task Login_de_desenvolvimento_nao_existe_em_producao()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await site.Visit().Client.GetAsync("/dev/login", Ct)).StatusCode);
    }

    [Fact]
    public async Task Cabecalhos_protegem_o_navegador()
    {
        var response = await site.Visit().Client.GetAsync("/", Ct);
        var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));

        Assert.DoesNotContain("unsafe-", policy);
        Assert.Contains("script-src 'self';", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("object-src 'none'", policy);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    public async Task Cookies_saem_travados()
    {
        var response = await site.Visit().Client.GetAsync("/regras", Ct);

        foreach (var cookie in response.Headers.GetValues("Set-Cookie"))
        {
            Assert.StartsWith("__Host-", cookie);
            Assert.Contains("secure", cookie);
            Assert.Contains("httponly", cookie);
            Assert.Contains("samesite=", cookie);
        }
    }

    [Fact]
    public async Task Sessao_nova_nao_repete_a_anterior()
    {
        var ana = await site.SignInAsync("Ana");
        await using var scope = site.Services.CreateAsyncScope();
        var second = await scope.ServiceProvider.GetRequiredService<SessionService>()
            .StartAsync(new Microsoft.AspNetCore.Http.DefaultHttpContext(), ana.Account, Ct);

        var sessions = await site.Services.GetRequiredService<ISessionRepository>().ListActiveAsync(ana.Account.Id, Ct);

        Assert.Equal(2, sessions.Count);
        Assert.Contains(sessions, s => s.Id == SessionService.CurrentSessionId(second));
    }
}
