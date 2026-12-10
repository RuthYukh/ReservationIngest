using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using ReservationIngest.Api.Data;
using ReservationIngest.Api.Endpoints;
using ReservationIngest.Api.Infrastructure;
using ReservationIngest.Api.RateLimiting;
using ReservationIngest.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
// Resolved lazily so test overrides of ConnectionStrings:Default are honoured.
builder.Services.AddSingleton<IDbConnectionFactory>(sp => new DbConnectionFactory(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("Default") ?? "Data Source=reservations.db"));
builder.Services.AddSingleton<SchemaInitializer>();
builder.Services.AddSingleton<ReservationRepository>();
builder.Services.AddSingleton<StatsRepository>();
builder.Services.AddSingleton<IngestService>();
builder.Services.AddSingleton<SupplierRateLimiter>();

builder.Services.Configure<JsonOptions>(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();

await app.Services.GetRequiredService<SchemaInitializer>().InitializeAsync();

app.UseExceptionHandler();
app.MapReservationEndpoints();

app.Run();

// Exposed so WebApplicationFactory<Program> can boot the app in tests.
public partial class Program { }
