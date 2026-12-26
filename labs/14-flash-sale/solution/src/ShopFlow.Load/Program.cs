using ShopFlow.FlashSale;
using ShopFlow.Load;

// dotnet run -c Release --project src/ShopFlow.Load -- <experiment>
//   rush [desk]     100 phones, 10,000 clicks in 2 seconds. Desks: Naive RowLock Optimistic Conditional RedisLock RedisLua (default: all six)
//   room            RowLock and RedisLua, without and with a waiting room
//   crash           a process dies at the worst moment: what is left?
//   pause           a lock holder sleeps longer than its lease, without and with a fencing token
//   redis           Redis is killed during the sale, with different persistence settings
//   open [phones]   opens a sale, to try things by hand (default: 100)
//   reconcile       compares Redis with PostgreSQL and repairs
// Starts the shop on ports 5240 and 5241 and stops it again. Needs: docker compose up -d --wait
return args switch
{
    ["rush"] => await Rush.RunAsync([DeskKind.Naive, DeskKind.RowLock, DeskKind.Optimistic, DeskKind.Conditional, DeskKind.RedisLock, DeskKind.RedisLua]),
    ["rush", var desk] when Enum.TryParse<DeskKind>(desk, ignoreCase: true, out var kind) => await Rush.RunAsync([kind]),
    ["room"] => await Rush.CompareRoomAsync(),
    ["crash"] => await Crash.RunAsync(),
    ["pause"] => await Pause.RunAsync(),
    ["redis"] => await RedisRestart.RunAsync(),
    ["open"] => await Shop.OpenByHandAsync(100),
    ["open", var phones] when int.TryParse(phones, out var total) => await Shop.OpenByHandAsync(total),
    ["reconcile"] => await Shop.ReconcileByHandAsync(),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Experiments: rush [desk]   room   crash   pause   redis   open [phones]   reconcile");
    return 2;
}
