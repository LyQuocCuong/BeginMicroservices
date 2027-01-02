using ShopFlow.Ordering;

// "dotnet run -- schema export" writes schema.graphqls instead of starting the service.
return await OrderingApp.Build(args).RunWithGraphQLCommandsAsync(args);
