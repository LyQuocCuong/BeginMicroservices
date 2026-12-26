using ShopFlow.Load;

// dotnet run -c Release --project src/ShopFlow.Load -- <experiment>
//   noon hot [level]     one product expires while everybody looks at it (all levels: about 1.5 minutes)
//   noon many [level]    300 products expire together (all levels: about 1.5 minutes)
//   price                how long the other replicas show the old price
//   redis dead [level]   Redis is stopped in the middle of the rush (all levels: about 2.5 minutes)
//   redis slow [level]   Redis answers, but one second late
//   seed                 creates the demo data again
// Starts three Catalog replicas on ports 5231-5233 and stops them again. Needs: docker compose up -d --wait
return args switch
{
    ["noon", "hot"] => await Noon.RunAsync(products: 1, [0, 1, 2, 3, 6]),
    ["noon", "many"] => await Noon.RunAsync(products: 300, [0, 1, 2, 3, 6]),
    ["noon", "hot", var level] => await Noon.RunAsync(products: 1, [int.Parse(level)]),
    ["noon", "many", var level] => await Noon.RunAsync(products: 300, [int.Parse(level)]),
    ["price"] => await PriceChange.RunAsync(),
    ["redis", "dead" or "slow"] => await RedisTrouble.RunAsync(args[1], [2, 3, 4, 5, 6]),
    ["redis", "dead" or "slow", var level] => await RedisTrouble.RunAsync(args[1], [int.Parse(level)]),
    ["seed"] => await Replicas.SeedAsync(force: true),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Experiments: noon hot|many [level]   price   redis dead|slow [level]   seed");
    return 2;
}
