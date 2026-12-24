using System.Text.Json;

namespace ShopFlow.Coupling;

public sealed record Call(string To, int Times);
public sealed record UseCase(string Name, Call[] Calls);
public sealed record Design(string Name, UseCase[] UseCases);

/// <summary>What one request costs at run time in a given design.</summary>
public sealed record CallCost(string UseCase, int RoundTrips, int Services, double Availability, double NetworkMs)
{
    /// <param name="availability">Of EACH service, the one that receives the request included.</param>
    /// <param name="roundTripMs">Assumed network time per call; calls are made one after the other.</param>
    public static CallCost Of(UseCase useCase, double availability, double roundTripMs)
    {
        var roundTrips = useCase.Calls.Sum(c => c.Times);
        var services = useCase.Calls.Select(c => c.To).Distinct().Count() + 1;
        return new CallCost(useCase.Name, roundTrips, services, Math.Pow(availability, services), roundTrips * roundTripMs);
    }

    public static IReadOnlyList<Design> Load(string path) =>
        JsonSerializer.Deserialize<Design[]>(File.ReadAllText(path), JsonSerializerOptions.Web)!;
}
