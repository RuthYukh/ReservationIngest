var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.Run();

// Exposed so WebApplicationFactory<Program> can boot the app in tests.
public partial class Program { }
