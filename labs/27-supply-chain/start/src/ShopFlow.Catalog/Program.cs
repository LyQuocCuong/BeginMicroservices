using Humanizer;
using ShopFlow.Contracts;

var app = WebApplication.CreateSlimBuilder(args).Build();
app.MapGet("/health", () => "ok");
app.MapGet("/version", () => new { service = "catalog", commit = Build.Commit });
app.MapGet("/products/1", () => new { id = 1, name = "coffee mug".Humanize(LetterCasing.Title), price = new Money(129_000).ToString() });
app.Run();
