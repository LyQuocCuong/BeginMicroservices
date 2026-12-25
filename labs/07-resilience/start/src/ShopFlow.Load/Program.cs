using ShopFlow.Load;

// dotnet run -c Release --project src/ShopFlow.Load -- <experiment>
//   incident [level]   the slow bank, layer by layer (all levels: about 3 minutes)
//   flaky              5% random errors, without and with retry
//   multiply           one checkout, three tiers that all retry
//   metastable         the bank recovers, the shop does not
//   hedge              slow tail of a read, without and with hedging
// Starts Web, Ordering and Payment on ports 5170-5172 and stops them again. Needs: docker compose up -d --wait
return args switch
{
    ["incident"] => await Experiments.IncidentAsync(Enumerable.Range(0, Settings.LastLevel + 1)),
    ["incident", var level] when int.TryParse(level, out var n) && n >= 0 && n <= Settings.LastLevel => await Experiments.IncidentAsync([n]),
    ["incident", "save-first-only"] => await Experiments.SaveFirstOnlyAsync(),
    ["flaky"] => await Experiments.FlakyAsync(),
    ["multiply"] => await Experiments.MultiplyAsync(),
    ["metastable"] => await Experiments.MetastableAsync(),
    ["hedge"] => await Experiments.HedgeAsync(),
    _ => Experiments.Usage(),
};
