using ShopFlow.Contracts;

var app = WebApplication.CreateSlimBuilder(args).Build();
app.MapGet("/health", () => "ok");
app.MapGet("/version", () => new { service = "ordering", commit = Build.Commit });
app.MapGet("/orders/1", () => new { id = 1, total = new Money(258_000).ToString() });
app.Run();
