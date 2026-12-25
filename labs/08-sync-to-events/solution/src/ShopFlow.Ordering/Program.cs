using ShopFlow.Ordering;

// dotnet run --project src/ShopFlow.Ordering -- --urls http://localhost:5180
var app = await OrderingApp.BuildAsync(args);
await app.RunAsync();
