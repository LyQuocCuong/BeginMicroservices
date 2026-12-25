using System.Net.Http.Json;
using ShopFlow.Streaming;

// check    --subject orders.v1-value --file src/ShopFlow.Streaming/Schemas/order-event.v2.avsc     (every pull request)
// register --subject orders.v1-value --file ...                                                    (after the merge, before the deploy)
// level    --subject orders.v1-value --to BACKWARD_TRANSITIVE | NONE | ...
var options = args.Skip(1).Chunk(2).Where(p => p.Length == 2).ToDictionary(p => p[0].TrimStart('-'), p => p[1], StringComparer.OrdinalIgnoreCase);
var registry = Environment.GetEnvironmentVariable("LAB10_REGISTRY") ?? new ConsumerOptions().Registry;
using var http = new HttpClient { BaseAddress = new Uri(registry.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
var subject = options.GetValueOrDefault("subject", OrderSchemas.SubjectOf(OrdersTopic.Name));

try
{
    switch (args.FirstOrDefault())
    {
        case "check":
            var answer = await new SchemaGate(http).CheckAsync(subject, await File.ReadAllTextAsync(options["file"]));
            foreach (var reason in answer.Reasons) Console.WriteLine($"REFUSED  {subject} ({answer.Level}): {reason}");
            if (answer.Passed) Console.WriteLine($"OK       {subject} ({answer.Level}): compatible with every registered version");
            return answer.Passed ? 0 : 1;

        case "register":
            using (var response = await http.PostAsJsonAsync($"subjects/{subject}/versions", new { schema = await File.ReadAllTextAsync(options["file"]) }))
            {
                Console.WriteLine($"{(response.IsSuccessStatusCode ? "OK      " : "REFUSED ")} {subject}: {await response.Content.ReadAsStringAsync()}");
                return response.IsSuccessStatusCode ? 0 : 1;
            }

        case "level":
            using (var response = await http.PutAsJsonAsync($"config/{subject}", new { compatibility = options["to"] }))
            {
                Console.WriteLine($"{subject}: {await response.Content.ReadAsStringAsync()}");
                return response.IsSuccessStatusCode ? 0 : 1;
            }

        default:
            Console.WriteLine("check | register | level   (options: see Program.cs)");
            return 2;
    }
}
catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or KeyNotFoundException)
{
    Console.WriteLine($"ERROR    {e.Message}");      // not "OK": a gate that cannot ask must not let anything pass
    return 2;
}
