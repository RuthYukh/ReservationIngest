using ReservationIngest.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
// Resolved lazily so test overrides of ConnectionStrings:Default are honoured.
builder.Services.AddSingleton<IDbConnectionFactory>(sp => new DbConnectionFactory(
    sp.GetRequiredService<IConfiguration>().GetConnectionString("Default") ?? "Data Source=reservations.db"));
builder.Services.AddSingleton<SchemaInitializer>();
builder.Services.AddSingleton<ReservationRepository>();
builder.Services.AddSingleton<StatsRepository>();

var app = builder.Build();

await app.Services.GetRequiredService<SchemaInitializer>().InitializeAsync();

app.Run();

// Exposed so WebApplicationFactory<Program> can boot the app in tests.
public partial class Program { }
