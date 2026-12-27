using System.Diagnostics;
using System.Text;
using Confluent.Kafka;

namespace ShopFlow.Telemetry;

/// <summary>
/// HttpClient and ASP.NET Core pass the trace on by themselves, in the header "traceparent". The Kafka client does not: a message
/// without that header starts a new trace, and the story of the order is cut in two.
/// </summary>
public static class MessageTrace
{
    public const string Header = "traceparent";

    /// <param name="parent">The traceparent of whoever wanted this message, possibly long ago and in another process (outbox).</param>
    public static Activity? StartSend(string topic, string? parent)
    {
        ActivityContext.TryParse(parent, null, isRemote: true, out var context);   // no parent, or nonsense: a trace of its own
        return Start($"send {topic}", ActivityKind.Producer, context, topic, "send");
    }

    /// <summary>The span of sending becomes the parent of the processing, whichever service does that.</summary>
    public static void Inject(Activity? sending, Headers headers)
    {
        if (sending?.Id is { } id) headers.Add(Header, Encoding.ASCII.GetBytes(id));
    }

    public static Activity? StartProcess(string topic, Headers? headers)
    {
        var value = headers is not null && headers.TryGetLastBytes(Header, out var bytes) ? Encoding.ASCII.GetString(bytes) : null;
        ActivityContext.TryParse(value, null, isRemote: true, out var context);
        // A child, because we take one message at a time. Whoever takes a batch needs links: a span has only one parent.
        return Start($"process {topic}", ActivityKind.Consumer, context, topic, "process");
    }

    private static Activity? Start(string name, ActivityKind kind, ActivityContext parent, string topic, string operation)
    {
        // The semantic conventions of OpenTelemetry. With the usual names, every tool knows that this is a message.
        var tags = new ActivityTagsCollection
        {
            ["messaging.system"] = "kafka", ["messaging.destination.name"] = topic,
            ["messaging.operation.name"] = operation, ["messaging.operation.type"] = operation,
        };
        // "default" as a parent means "take Activity.Current". Not here: the message decides, not what this thread did last.
        var ambient = Activity.Current;
        if (parent == default) Activity.Current = null;
        var activity = Telemetry.Source.StartActivity(name, kind, parent, tags);
        if (activity is null) Activity.Current = ambient;
        return activity;
    }
}
