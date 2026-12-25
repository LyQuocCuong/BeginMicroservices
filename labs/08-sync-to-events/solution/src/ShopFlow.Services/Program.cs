using ShopFlow.Services;

// dotnet run --project src/ShopFlow.Services -- --role loyalty --urls http://localhost:5185
var role = new ConfigurationBuilder().AddCommandLine(args).Build()["role"] ?? throw new ArgumentException("--role is missing");
var app = await ServiceApp.BuildAsync(role, args);
await app.RunAsync();
