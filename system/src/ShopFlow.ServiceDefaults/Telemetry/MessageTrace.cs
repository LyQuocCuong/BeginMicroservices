using System.Diagnostics;

namespace ShopFlow.ServiceDefaults.Telemetry;

/// <summary>
/// Wolverine passes the trace on by itself, HttpClient too. The Kafka client does not: a message without this header would be the end
/// of the story (Lab 20). Only strings in here, so that a service without Kafka does not get its client.
/// </summary>
public static class MessageTrace
{
    public const string Header = "traceparent";

    /// <summary>A child of what this thread is doing. Its Id goes into the header.</summary>
    public static Activity? StartSend(string topic) =>
        ServiceTelemetry.Source.StartActivity($"send {topic}", ActivityKind.Producer, default(ActivityContext), Tags(topic, "send", 1));

    /// <summary>
    /// A span has one parent, and a batch has many. So the batch is a trace of its own with a LINK to every message in it. As children
    /// of the orders they would also come back: rebuilding the read model reads every order since the first one, and each of those
    /// traces, months old, would grow a new branch.
    /// </summary>
    /// <param name="traceparents">null: that message has no header, for example because it is older than this code.</param>
    public static Activity? StartBatch(string topic, IReadOnlyCollection<string?> traceparents)
    {
        List<ActivityLink> links = [];
        foreach (var traceparent in traceparents)
            if (ActivityContext.TryParse(traceparent, null, isRemote: true, out var order)) links.Add(new(order));

        Activity.Current = null;   // a trace of its own, whatever this thread did before
        return ServiceTelemetry.Source.StartActivity($"process {topic}", ActivityKind.Consumer, default(ActivityContext), Tags(topic, "process", traceparents.Count), links);
    }

    /// <summary>The names of OpenTelemetry: with them, every tool knows that this is a message.</summary>
    private static ActivityTagsCollection Tags(string topic, string operation, int messages) => new()
    {
        ["messaging.system"] = "kafka", ["messaging.destination.name"] = topic,
        ["messaging.operation.name"] = operation, ["messaging.operation.type"] = operation,
        ["messaging.batch.message_count"] = messages,
    };
}
