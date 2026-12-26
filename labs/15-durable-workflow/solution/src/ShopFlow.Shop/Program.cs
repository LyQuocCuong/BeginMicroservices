using ShopFlow.Shop;

// The neighbours of Fulfilment (Inventory, Payment, Shipping, mail) in one simulated host.   Port 5251.
await ShopHost.Build(args, "http://localhost:5251").RunAsync();
