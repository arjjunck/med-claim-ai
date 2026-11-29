using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Npgsql;
using MediClaim.Api;
using Microsoft.OpenApi; 
using MediClaim.Infrastructure;
using System.Text;
using MediClaim.Application.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using MediClaim.Application.Documents;
using MediClaim.Application.Claims;
using MediClaim.Application.Chat;
using MediClaim.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
var builder = WebApplication.CreateBuilder(args);

// Error monitoring. Off unless Sentry:Dsn (or SENTRY_DSN) is set. No request bodies or user IPs are sent:
// questions and documents can contain medical data.
builder.WebHost.UseSentry(options =>
{
    options.Dsn = builder.Configuration["Sentry:Dsn"] ?? Environment.GetEnvironmentVariable("SENTRY_DSN") ?? "";
    options.SendDefaultPii = false;
    options.MaxRequestBodySize = Sentry.Extensibility.RequestSize.None;
    options.TracesSampleRate = 0.1;
});

// Add controllers
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<MediClaim.Api.Services.HttpTenantContext>();
builder.Services.AddScoped<MediClaim.Infrastructure.Tenancy.ITenantContext>(
    sp => sp.GetRequiredService<MediClaim.Api.Services.HttpTenantContext>());
builder.Services.AddScoped<MediClaim.Api.Services.DocumentIngestionService>();
builder.Services.AddSingleton<MediClaim.Api.Services.IngestionQueue>();
builder.Services.AddHostedService<MediClaim.Api.Services.IngestionWorker>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.Configure<MediClaim.Infrastructure.Search.RetrievalOptions>(
    builder.Configuration.GetSection(MediClaim.Infrastructure.Search.RetrievalOptions.SectionName));
builder.Services.AddScoped<PasswordService>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<TextChunker>();
builder.Services.AddScoped<ClaimRiskEngine>();

// NVIDIA API clients. The standard resilience handler retries transient failures (408, 429, 5xx,
// network errors) with exponential backoff and jitter, and adds per-attempt and total timeouts
// plus a circuit breaker. Answer generation is slow (reasoning model), so it gets longer timeouts.
void UseNvidiaAuth(HttpClient client)
{
    client.DefaultRequestHeaders.Authorization =
        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", builder.Configuration["OpenAI:ApiKey"]);
    client.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns timeouts
}

builder.Services.AddHttpClient<EmbeddingService>(UseNvidiaAuth)
    .AddStandardResilienceHandler(options =>
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(20);
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(40);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(60);
    });

builder.Services.AddHttpClient<RerankService>(UseNvidiaAuth)
    .AddStandardResilienceHandler(options =>
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(15);
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
        options.Retry.MaxRetryAttempts = 1;
    });

builder.Services.AddHttpClient<AiAnswerService>(UseNvidiaAuth)
    .AddStandardResilienceHandler(options =>
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(120);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(150);
        options.Retry.MaxRetryAttempts = 2;
    });
builder.Services.AddScoped<MediClaim.Infrastructure.Search.HybridSearchService>();
builder.Services.AddScoped<MediClaim.Api.Services.RetrievalPipeline>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)
            )
        };
    });

// Add Swagger/OpenAPI
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MediClaim AI API",
        Version = "v1",
        Description = "Backend API for MediClaim AI - Medical Document Assistant and Claim Risk Explainer"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste your JWT token here."
    });
});
// Allow the React frontend (local dev by default; set Cors:AllowedOrigins to override)
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:5173" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactClient", policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddMediClaimRateLimiting(builder.Configuration);

// Tracing: one trace per request with spans for retrieval (rag.retrieve), generation (rag.generate),
// ingestion, outgoing HTTP calls (NVIDIA) and SQL (Npgsql). Exported over OTLP only when
// OTEL_EXPORTER_OTLP_ENDPOINT is set (Langfuse, Jaeger, Azure Monitor...); otherwise nothing leaves
// the process. Observability:ConsoleExporter=true prints spans for local debugging.
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("mediclaim-api"))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(MediClaim.Application.Chat.RagTelemetry.SourceName, "MediClaim.Ingestion")
            .AddAspNetCoreInstrumentation(options => options.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
            .AddHttpClientInstrumentation()
            .AddNpgsql();
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            tracing.AddOtlpExporter();
        if (builder.Configuration.GetValue<bool>("Observability:ConsoleExporter"))
            tracing.AddConsoleExporter();
    });

// Behind nginx / Azure Container Apps ingress the client IP arrives in X-Forwarded-For.
// Trust exactly one proxy hop so per-IP limits see the real client, not the proxy.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

// Apply EF Core migrations on startup when enabled (used by Docker)
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    // Migrations run as the owner, without the tenant interceptors (DDL is not subject to RLS).
    using var maintenance = DependencyInjection.CreateMaintenanceContext(
        DependencyInjection.ResolveConnectionString(app.Configuration));
    maintenance.Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("ReactClient");

app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();

app.Run();