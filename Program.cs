using Microsoft.OpenApi.Models;
using Virgil.Api.Data;
using Virgil.Api.Filters;
using Virgil.Api.Middleware;
using Virgil.Api.Pipeline;
using Virgil.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// =======================================================
// KESTREL — Stable ports for Office Add-in
// =======================================================

builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenLocalhost(5000);
    k.ListenLocalhost(5001, o => o.UseHttps());
});

// =======================================================
// LOGGING
// =======================================================

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// =======================================================
// CONTROLLERS
// =======================================================

builder.Services
    .AddControllers(o =>
    {
        o.Filters.Add<ValidateModelFilter>();
        o.SuppressAsyncSuffixInActionNames = false;
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy =
            System.Text.Json.JsonNamingPolicy.CamelCase;

        o.JsonSerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;

        o.JsonSerializerOptions.WriteIndented =
            builder.Environment.IsDevelopment();
    });

// =======================================================
// SWAGGER
// =======================================================

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Virgil — AI Layout Advisor API",
        Version = "v1",
        Description =
            "AI-powered layout suggestion engine for PowerPoint slides."
    });
});

// =======================================================
// CORS — OFFICE ADD-IN SAFE
// =======================================================

builder.Services.AddCors(o =>
{
    o.AddPolicy("OfficeAddin", p =>
    {
        p.WithOrigins(
                "https://localhost:3000",
                "https://localhost:3001")
         .AllowAnyHeader()
         .AllowAnyMethod()
         .AllowCredentials()
         .SetIsOriginAllowed(_ => true);
    });
});

// =======================================================
// LLM PROVIDER
// =======================================================

var config = builder.Configuration;
var provider = config["Llm:Provider"] ?? "ollama";

if (provider.Equals("openai", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<ILlmService, OpenAiLlmService>(c =>
    {
        c.BaseAddress =
            new Uri(config["Llm:OpenAi:BaseUrl"]
            ?? "https://api.openai.com");

        c.Timeout =
            TimeSpan.FromSeconds(
                config.GetValue("Llm:TimeoutSeconds", 60));
    });
}
else
{
    builder.Services.AddHttpClient<ILlmService, OllamaLlmService>(c =>
    {
        c.BaseAddress =
            new Uri(config["Llm:Ollama:BaseUrl"]
            ?? "http://localhost:11434");

        c.Timeout =
            TimeSpan.FromSeconds(
                config.GetValue("Llm:TimeoutSeconds", 120));
    });
}

// =======================================================
// APP SERVICES
// =======================================================

builder.Services.AddSingleton<ITemplateRepository, TemplateRepository>();
builder.Services.AddScoped<ISlideProcessingPipeline, SlideProcessingPipeline>();
builder.Services.AddHttpContextAccessor();


// =======================================================
// BUILD APP
// =======================================================

var app = builder.Build();

// =======================================================
// MIDDLEWARE PIPELINE
// =======================================================

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Virgil API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseHttpsRedirection();

app.UseCors("OfficeAddin");

app.UseRouting();

app.UseAuthorization();

app.MapControllers();

app.Run();