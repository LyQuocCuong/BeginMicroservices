// The second service. It is here because one chart has to fit both: this one has no database and nothing to migrate.
var app = WebApplication.CreateSlimBuilder(args).Build();
app.MapGet("/health/live", () => "ok");
app.MapGet("/health/ready", () => "ok");
app.MapGet("/products", () => new[] { new { id = 1, name = "Coffee mug", price = 129_000 } });
app.Run();
