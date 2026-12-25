using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApplicationOptions(builder.Configuration)
    .AddApplicationServices()
    .AddWebSecurity(builder.Configuration, builder.Environment);
builder.Services.AddControllersWithViews()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
}

var app = builder.Build();

await app.Services.GetRequiredService<Database>().InitializeAsync(CancellationToken.None);

app.UseForwardedHeaders();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseExceptionHandler("/erro");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/erro", "?code={0}");
app.UseSecurityHeaders();
app.UsePublicOriginForOAuth(app.Configuration["App:PublicBaseUrl"]);

app.UseStaticFiles();
app.UseWebSockets();
// Limite geral por IP antes de tudo, inclusive da volta do Google, que o UseAuthentication responde.
app.UseGlobalRateLimit();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
// Limites de cada rota depois do login: os de gravação e busca são por usuário.
app.UseRateLimiter();
app.UseAuthorization();

app.MapHub<PokemonNotionApi.Infrastructure.Realtime.FicharioHub>(PokemonNotionApi.Infrastructure.Realtime.FicharioHub.Path);
app.MapControllers();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
