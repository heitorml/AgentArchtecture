using AgentArchtecture.Telemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AgentArchtecture.Pipeline;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

// AgentArchtecture.Api — o agente atrás de uma API real:
// login JWT → rota autenticada → resposta em streaming (Server-Sent Events).

var builder = WebApplication.CreateBuilder(args);

// Monitoramento genérico (OpenTelemetry/OTLP): o destino — Datadog,
// Application Insights ou Kibana/Elastic — é escolhido por configuração
// (OTEL_EXPORTER_OTLP_ENDPOINT), sem mudar uma linha de código.
builder.Logging.AddOpenTelemetry(logging => logging.AddOtlpExporter());
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("agentarchtecture-api"))
    .WithTracing(tracing => tracing
        .AddSource(AgentTelemetry.SourceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddMeter(AgentTelemetry.SourceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? "chave-de-demonstracao-troque-em-producao-0123456789";
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));


builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            IssuerSigningKey = signingKey,
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<AgentPipeline>();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Login de demonstração. Em produção: provedor de identidade (Entra ID, Auth0...),
// senha com hash e MFA — nunca credencial fixa no código.
app.MapPost("/api/auth/login", (LoginRequest request) =>
{
    if (request.Username != "demo" || request.Password != "demo123")
        return Results.Unauthorized();

    var token = new JwtSecurityToken(
        claims: [new Claim(ClaimTypes.NameIdentifier, request.Username),
                 new Claim("scope", "chat:send status:read")],
        expires: DateTime.UtcNow.AddHours(1),
        signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

    return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token) });
});

// Rota autenticada com streaming SSE. POST (não GET) porque a pergunta vai no
// corpo e o token no header — por isso o front usa fetch + ReadableStream,
// não EventSource (que só faz GET e não manda Authorization).
app.MapPost("/api/chat/stream", async (
    ChatRequest request, ClaimsPrincipal user, AgentPipeline pipeline,
    HttpContext http, CancellationToken cancellationToken) =>
{
    var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonimo";
    http.Response.Headers.ContentType = "text/event-stream";
    http.Response.Headers.CacheControl = "no-cache";

    await foreach (var chunk in pipeline.HandleMessageStreamAsync(
        Guid.NewGuid().ToString(), userId, request.Message, cancellationToken))
    {
        var payload = JsonSerializer.Serialize(new { token = chunk });
        await http.Response.WriteAsync($"event: token\ndata: {payload}\n\n", cancellationToken);
        await http.Response.Body.FlushAsync(cancellationToken);
    }

    await http.Response.WriteAsync("event: done\ndata: {}\n\n", cancellationToken);
}).RequireAuthorization();

app.Run();

record LoginRequest(string Username, string Password);
record ChatRequest(string Message);
