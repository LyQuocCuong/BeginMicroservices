using ShopFlow.Bench;

// Everything runs in this process on free ports, except `watch`, which talks to a running Inventory.
switch (args.FirstOrDefault())
{
    case "compare": await Compare.RunAsync(); break;
    case "hang": await Hang.RunAsync(); break;
    case "balance": await Balance.RunAsync(); break;
    case "watch": await Watch.RunAsync(args.ElementAtOrDefault(1) ?? "http://127.0.0.1:5153"); break;
    default:
        Console.WriteLine("usage: compare | hang | balance | watch [inventory-grpc-url]");
        return 1;
}
return 0;
