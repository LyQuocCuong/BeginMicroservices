using Avro;

namespace ShopFlow.Streaming;

/// <summary>The versions of the contract, as files next to the code.</summary>
public static class OrderSchemas
{
    public static RecordSchema V1 { get; } = Load("order-event.v1.avsc");
    // TODO Lab 10 (1): Schemas/order-event.v2.avsc is what somebody wrote that night: the number simply became an object.
    //   Change the file (JSON has no comments, so the task is written here) until the registry accepts it under BACKWARD_TRANSITIVE.
    //   - the topic holds 30 days of events in which amount is a long, and a consumer with version 2 must read them
    //   - in Avro the "type" of a field may be a list of types. Keep the record Money as it is
    //   - leave order-event.v2-swap.avsc alone: the drills need it
    public static RecordSchema V2 { get; } = Load("order-event.v2.avsc");
    /// <summary>What somebody did that night: the number simply became an object. Only for the drills.</summary>
    public static RecordSchema V2Swap { get; } = Load("order-event.v2-swap.avsc");

    public static RecordSchema Version(int version) => version switch
    {
        1 => V1,
        2 => V2,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "Known versions: 1 and 2"),
    };

    /// <summary>The default of every Confluent serializer: one subject per topic, <c>-value</c> or <c>-key</c> at the end.</summary>
    public static string SubjectOf(string topic) => $"{topic}-value";

    public static string Text(string file)
    {
        using var reader = new StreamReader(typeof(OrderSchemas).Assembly.GetManifestResourceStream(file) ?? throw new FileNotFoundException(file));
        return reader.ReadToEnd();
    }

    private static RecordSchema Load(string file) => (RecordSchema)Schema.Parse(Text(file));
}
