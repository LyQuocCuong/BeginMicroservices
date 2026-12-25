using ShopFlow.Catalog;

await using var catalog = await CatalogHost.StartAsync(new Uri("http://127.0.0.1:5153"), restPort: 5150, grpcPort: 5151);
Console.WriteLine($"Catalog: REST {catalog.RestUrl}  gRPC {catalog.GrpcUrl}  (Ctrl+C to stop)");
await catalog.WaitForShutdownAsync();
