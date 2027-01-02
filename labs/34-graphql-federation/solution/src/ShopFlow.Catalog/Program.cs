using ShopFlow.Catalog;

// "dotnet run -- schema export" writes schema.graphqls instead of starting the service.
return await CatalogApp.Build(args).RunWithGraphQLCommandsAsync(args);
