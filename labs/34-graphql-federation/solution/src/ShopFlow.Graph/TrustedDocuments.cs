using System.Security.Cryptography;
using System.Text;
using HotChocolate.Execution;
using HotChocolate.Language;
using HotChocolate.PersistedOperations;

namespace ShopFlow.Graph;

public sealed record TrustedDocument(string Id, string Client, string Name, string Text);

/// <summary>Every query that our own clients can send, read from files when the gateway starts. The id is the hash of the text.</summary>
public sealed class TrustedDocuments(IReadOnlyList<TrustedDocument> all) : IOperationDocumentStorage
{
    // Two clients may use the very same query. That is one document.
    private readonly Dictionary<string, OperationDocumentSourceText> _byId =
        all.DistinctBy(document => document.Id).ToDictionary(document => document.Id, document => new OperationDocumentSourceText(document.Text));

    public IReadOnlyList<TrustedDocument> All => all;

    public static TrustedDocuments Load(string directory) => new([.. Directory
        .EnumerateFiles(directory, "*.graphql", SearchOption.AllDirectories).Order()
        .Select(file =>
        {
            // Git may change line ends. The id must not change with them.
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            return new TrustedDocument(IdOf(text), Path.GetFileName(Path.GetDirectoryName(file))!, Path.GetFileNameWithoutExtension(file), text);
        })]);

    public static string IdOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public ValueTask<IOperationDocument?> TryReadAsync(OperationDocumentId documentId, CancellationToken ct = default) =>
        new(_byId.GetValueOrDefault(documentId.Value));

    /// <summary>Nobody can add a document while we run: that would be the open door again, with one more step.</summary>
    public ValueTask SaveAsync(OperationDocumentId documentId, IOperationDocument document, CancellationToken ct = default) =>
        throw new NotSupportedException("Documents come with a release.");
}
