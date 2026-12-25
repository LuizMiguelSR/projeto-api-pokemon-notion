using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MySqlConnector;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;
using Testcontainers.MySql;

namespace PokemonNotionApi.Tests;

/// <summary>O site em modo Production, com MySQL real e sem tarefas em segundo plano nem internet.</summary>
public sealed partial class SiteFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Admin = "admin@exemplo.test";
    private const string IpHeader = "X-Teste-Ip";
    private static int _nextIp;
    private readonly MySqlContainer _mysql = new MySqlBuilder("docker.io/library/mysql:8.4").Build();

    public async ValueTask InitializeAsync() => await _mysql.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _mysql.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Database:ConnectionString", _mysql.GetConnectionString());
        builder.UseSetting("Security:DataKey", Convert.ToBase64String(new byte[32]));
        builder.UseSetting("Security:IndexKey", Convert.ToBase64String(Enumerable.Repeat((byte)1, 32).ToArray()));
        builder.UseSetting("Authentication:Google:ClientId", "teste");
        builder.UseSetting("Authentication:Google:ClientSecret", "teste");
        builder.UseSetting("DevAuth:Enabled", "true"); // mesmo ligado por engano, não pode valer em produção
        builder.ConfigureServices(services =>
        {
            foreach (var job in services.Where(s => s.ServiceType == typeof(IHostedService) &&
                         s.ImplementationType?.Namespace?.StartsWith("PokemonNotionApi", StringComparison.Ordinal) == true).ToList())
                services.Remove(job);
            services.AddTransient<IStartupFilter, ClientIpFilter>();
        });
    }

    /// <summary>Visitante com IP próprio, para um teste não gastar o limite de requisições do outro.</summary>
    public Visitor Visit(string? ip = null)
    {
        var cookies = new CookieContainer();
        var client = CreateDefaultClient(new Uri("https://localhost"), new CookieContainerHandler(cookies));
        var number = Interlocked.Increment(ref _nextIp);
        client.DefaultRequestHeaders.Add(IpHeader, ip ?? $"203.0.{number / 250}.{number % 250 + 1}");
        return new Visitor(client, cookies);
    }

    /// <summary>Entra como a conta (criada com convite de um admin, como no site) e devolve o navegador logado.</summary>
    public async Task<Member> SignInAsync(string name, bool admin = false, string? ip = null)
    {
        var account = await CreateAccountAsync(name, admin);
        var visitor = Visit(ip);
        await using var scope = Services.CreateAsyncScope();
        var principal = await scope.ServiceProvider.GetRequiredService<SessionService>()
            .StartAsync(new DefaultHttpContext(), account, CancellationToken.None);
        var options = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var now = DateTimeOffset.UtcNow;
        var ticket = new AuthenticationTicket(principal,
            new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = now.AddDays(1) },
            CookieAuthenticationDefaults.AuthenticationScheme);
        visitor.Cookies.Add(new Cookie(options.Cookie.Name!, options.TicketDataFormat.Protect(ticket), "/", "localhost") { Secure = true });
        return new Member(visitor.Client, visitor.Cookies, account);
    }

    private async Task<UserAccount> CreateAccountAsync(string name, bool admin)
    {
        var users = Services.GetRequiredService<IUserRepository>();
        string? invite = null;
        if (!admin)
        {
            var owner = await users.SignInFromGoogleAsync("dono", Admin, "Dono", true, null, CancellationToken.None);
            // Cada conta usa o próprio convite; os já usados não contam no limite de pendentes.
            invite = await Services.GetRequiredService<IInviteRepository>().CreateAsync(owner.Account!.Id, CancellationToken.None);
        }
        var id = Guid.NewGuid().ToString("N");
        var result = await users.SignInFromGoogleAsync(id, $"{id}@exemplo.test", name, admin, invite, CancellationToken.None);
        Assert.Equal(SignInStatus.Ok, result.Status);
        return result.Account!;
    }

    public async Task ExecuteAsync(string sql, params (string Name, object Value)[] values)
    {
        await using var connection = new MySqlConnection(_mysql.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection);
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class ClientIpFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[IpHeader], out var ip)) context.Connection.RemoteIpAddress = ip;
                return following(context);
            });
            next(app);
        };
    }

    [GeneratedRegex("<meta name=\"csrf-token\" content=\"([^\"]+)\"")]
    public static partial Regex CsrfToken();
}

public record Visitor(HttpClient Client, CookieContainer Cookies)
{
    public async Task<string> TokenAsync()
    {
        var html = await Client.GetStringAsync("/regras");
        return SiteFixture.CsrfToken().Match(html).Groups[1].Value;
    }

    /// <summary>POST de formulário com o token antiforgery da própria sessão.</summary>
    public async Task<HttpResponseMessage> PostAsync(string url, params (string Name, string Value)[] fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value)))
        };
        request.Headers.Add("RequestVerificationToken", await TokenAsync());
        return await Client.SendAsync(request);
    }
}

public sealed record Member(HttpClient Client, CookieContainer Cookies, UserAccount Account) : Visitor(Client, Cookies);

[CollectionDefinition(Name)]
public sealed class SiteCollection : ICollectionFixture<SiteFixture>
{
    public const string Name = "site";
}
