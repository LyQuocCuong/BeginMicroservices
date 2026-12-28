using System.Text.Json.Nodes;

namespace ShopFlow.Pipeline;

/// <summary>Where an image comes from, in the words of SLSA (https://slsa.dev/spec/v1.2/build-provenance). The pipeline signs it; the cluster reads it.</summary>
public static class Provenance
{
    public static JsonObject Describe(Source source, string service, string builder, string run, DateTimeOffset now) => new()
    {
        ["buildDefinition"] = new JsonObject
        {
            ["buildType"] = "https://shopflow.example/build/dotnet-service/v1",
            // TODO Lab 27 (2): "Which commit is it, and from which branch?" The customer asks, and so does the policy of the cluster.
            ["externalParameters"] = new JsonObject { ["service"] = service }
        },
        ["runDetails"] = new JsonObject
        {
            ["builder"] = new JsonObject { ["id"] = builder },
            ["metadata"] = new JsonObject { ["invocationId"] = run, ["finishedOn"] = now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") }
        }
    };
}
