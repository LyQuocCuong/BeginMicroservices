using ShopFlow.Inventory;

await using var inventory = await InventoryHost.StartAsync(restPort: 5152, grpcPort: 5153);
Console.WriteLine($"Inventory: REST {inventory.RestUrl}  gRPC {inventory.GrpcUrl}  (Ctrl+C to stop)");
await inventory.WaitForShutdownAsync();
