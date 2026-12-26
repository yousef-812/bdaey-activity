var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/", () => "Hello from bdaey API");

app.Run();

// Exposed so WebApplicationFactory<Program> can start the app in tests.
public partial class Program;
