using MaintenX.Api.Application.Analytics;
using MaintenX.Api.Application.Assets;
using MaintenX.Api.Application.Authorization;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Facilities;
using MaintenX.Api.Application.Budgets;
using MaintenX.Api.Application.Inventory;
using MaintenX.Api.Application.MaintenanceSchedules;
using MaintenX.Api.Application.Reports;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Vendors;
using MaintenX.Api.Application.WorkOrders;
using MaintenX.Api.Common.Errors;
using MaintenX.Api.Common.Health;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// 1. Structured Logging and Configuration
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// 2. Global Exception Handling via Problem Details (RFC 7807)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// 3. Security Infrastructure (JWT Key Ring, Trusted Proxies, Rate Limiting)
builder.Services.AddMaintenXSecurity(builder.Configuration, builder.Environment);

// 4. PostgreSQL Persistence (EF Core 10)
builder.Services.AddMaintenXPersistence(builder.Configuration);

// 5. Multi-Tenancy Infrastructure (Verified Context Resolution)
builder.Services.AddMaintenXTenancy();

// 6. Platform Authorization Infrastructure (Authoritative Grant Resolution)
builder.Services.AddMaintenXAuthorization();

// 7. Facilities & Spatial Hierarchy Module
builder.Services.AddMaintenXFacilities();

// 8. Equipment Asset Catalog & Lifecycle Module
builder.Services.AddAssetsModule();

// 9. Reactive Work Order Management & Site Access Module
builder.Services.AddWorkOrdersModule();

// 10. Preventive Maintenance Scheduling & Meter Readings Module
builder.Services.AddMaintenanceSchedulesModule();

// 11. Executive SLA & Cost Analytics Module
builder.Services.AddAnalyticsModule();

// 12. Spare Parts & Inventory Ledger Module
builder.Services.AddInventoryModule();

// 13. Budget Management Module
builder.Services.AddBudgetModule();

// 14. Scoped Vendor Management Portal Module
builder.Services.AddVendorModule();

// 15. Compliance PDF & Excel Reports Module
builder.Services.AddReportsModule();

// 6. Health Checks
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgresql", tags: new[] { "ready", "db" });

// 7. OpenAPI / Swagger Documentation
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MaintenX API",
        Version = "v1",
        Description = "Modular Monolith backend API for MaintenX Facility Maintenance SaaS platform. " +
                      "All business API routes follow /api/v{version}/[module]/[resource] conventions.",
        Contact = new OpenApiContact
        {
            Name = "MaintenX Engineering Team",
            Email = "engineering@maintenx.internal"
        }
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT Bearer token containing valid signature, issuer, and 'kid' header."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// 8. CORS policy for frontend clients (Web Next.js dev server & Mobile clients)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowLocalClients", policy =>
    {
        policy.WithOrigins("http://localhost:3000", "http://127.0.0.1:3000")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// Configure the HTTP request pipeline.
// 1. Process trusted reverse proxy forwarded headers before any other middleware
app.UseForwardedHeaders();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "MaintenX API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("AllowLocalClients");

// 2. Authoritative MaintenX Security Pipeline (Authentication -> Rate Limiting -> Tenant Resolution -> Authorization)
app.UseMaintenXSecurity();

// -----------------------------------------------------------------------------
// Health Check Endpoints (Anonymous & Excluded from Rate Limiting)
// -----------------------------------------------------------------------------

// Liveness probe: responds 200 Healthy if API process is alive and accepting traffic
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false, // Shallow check
    ResponseWriter = HealthCheckResponseWriter.WriteResponse
}).WithTags("Health").AllowAnonymous().DisableRateLimiting();

// Readiness probe: verifies downstream dependencies (PostgreSQL database connectivity)
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = HealthCheckResponseWriter.WriteResponse
}).WithTags("Health").AllowAnonymous().DisableRateLimiting();

// -----------------------------------------------------------------------------
// Bootstrap Diagnostic & Versioning Route
// -----------------------------------------------------------------------------
app.MapGet("/api/v1/info", async (HttpContext context, IHostEnvironment env) =>
{
    var data = new
    {
        application = "MaintenX API",
        version = "1.0.0-bootstrap",
        environment = env.EnvironmentName,
        timestampUtc = DateTimeOffset.UtcNow,
        status = "Operational",
        apiVersioningConvention = "/api/v{version}/{module}/{resource}",
        plannedModules = new[]
        {
            "Tenancy",
            "Facilities",
            "Assets",
            "WorkOrders",
            "MaintenanceSchedules",
            "Notifications"
        }
    };
    context.Response.ContentType = "application/json; charset=utf-8";
    var options = new System.Text.Json.JsonSerializerOptions
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };
    await context.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(data, options));
}).WithName("GetApiInfo").WithTags("System").AllowAnonymous().DisableRateLimiting();

// -----------------------------------------------------------------------------
// Restricted One-Shot Operational Bootstrap Mode (Does NOT start HTTP server)
// -----------------------------------------------------------------------------
if (args.Contains(PlatformAdminBootstrapCommand.CommandFlag, StringComparer.Ordinal))
{
    Environment.ExitCode = await PlatformAdminBootstrapCommand.ExecuteAsync(app.Services, args);
    return;
}

// -----------------------------------------------------------------------------
// Module Endpoint Discovery & Registration
// -----------------------------------------------------------------------------
foreach (var module in app.Services.GetServices<IModule>())
{
    module.MapEndpoints(app);
}

app.Logger.LogInformation("MaintenX API bootstrapping in {Environment} mode", app.Environment.EnvironmentName);

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program { }
