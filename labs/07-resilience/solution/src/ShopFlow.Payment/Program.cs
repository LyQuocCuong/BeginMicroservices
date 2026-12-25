using ShopFlow.Payment;

// dotnet run --project src/ShopFlow.Payment        → http://localhost:5172
await (await PaymentApp.CreateAsync(args)).RunAsync();
