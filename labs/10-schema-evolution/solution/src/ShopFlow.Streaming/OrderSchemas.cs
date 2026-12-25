using Avro;

namespace ShopFlow.Streaming;

/// <summary>The versions of the contract, as files next to the code.</summary>
public static class OrderSchemas
{
    public static RecordSchema V1 { get; } = Load("order-event.v1.avsc");
    /// <summary>The planned change: <c>amount</c> is a number OR a Money. Old events stay readable.</summary>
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
