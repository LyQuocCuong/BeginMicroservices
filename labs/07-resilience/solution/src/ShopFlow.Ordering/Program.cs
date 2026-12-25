using ShopFlow.Ordering;

// dotnet run --project src/ShopFlow.Ordering        → http://localhost:5171
await (await OrderingApp.CreateAsync(args)).RunAsync();
