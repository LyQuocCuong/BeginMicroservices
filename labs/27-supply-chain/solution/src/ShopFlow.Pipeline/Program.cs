using System.Text.Json;
using ShopFlow.Pipeline;

// The two decisions of the pipeline that are worth testing. Everything else is a list of commands (lab.ps1, .github/workflows/release.yaml).
switch (args)
{
    case ["affected", var repository, var deployed]:
        var services = Affected.SinceLastRelease(repository, deployed, Console.Error.WriteLine);
        Console.WriteLine(JsonSerializer.Serialize(services));
        return 0;
    case ["provenance", var repository, var service, var builder, var run]:
        Console.WriteLine(Provenance.Describe(Git.Head(repository), service, builder, run, DateTimeOffset.UtcNow).ToJsonString());
        return 0;
    default:
        Console.Error.WriteLine("affected <repository> <folder with what is deployed> | provenance <repository> <service> <builder> <run>");
        return 1;
}
