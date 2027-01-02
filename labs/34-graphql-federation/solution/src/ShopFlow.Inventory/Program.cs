using ShopFlow.Inventory;

// "dotnet run -- schema export" writes schema.graphqls instead of starting the service.
return await InventoryApp.Build(args).RunWithGraphQLCommandsAsync(args);
