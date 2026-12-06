using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NJsonSchema;
using NSwag;
using NSwag.Generation.Processors;
using NSwag.Generation.Processors.Contexts;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;

/// <summary>
/// Removes the schema components the generator described only for responses that were replaced by an envelope
/// (a page type that is now <c>{ items }</c>, the CLR shape of <c>ApiResponse&lt;T&gt;</c> and the metadata types it
/// pulls in, ProblemDetails once errors are the envelope). Only components reachable from a replaced response and from
/// nothing else are removed; every other component is left alone. Runs as a document processor, after every operation.
/// </summary>
internal sealed partial class ComponentPruner : IDocumentProcessor
{
    private static readonly ConditionalWeakTable<OpenApiDocument, List<JsonSchema>> ReplacedSchemas = [];

    /// <summary>Notes that <paramref name="original"/>, a response schema the generator produced, is replaced by an envelope.</summary>
    public static void Replaced(OpenApiDocument document, JsonSchema? original)
    {
        if (original is not null)
        {
            ReplacedSchemas.GetValue(document, _ => []).Add(original);
        }
    }

    /// <inheritdoc />
    public void Process(DocumentProcessorContext context)
    {
        var document = context.Document;
        if (!ReplacedSchemas.TryGetValue(document, out var originals) || document.Definitions.Count == 0)
        {
            return;
        }

        ReplacedSchemas.Remove(document);
        var roots = originals.SelectMany(schema => IdsOf(schema, document)).ToHashSet(StringComparer.Ordinal);
        var tree = JsonNode.Parse(document.ToJson())!.AsObject();
        if (tree["components"] is not JsonObject components || components["schemas"] is not JsonObject schemaNodes)
        {
            return; // Only OpenAPI 3 documents are supported; a Swagger 2 document is left untouched.
        }

        components.Remove("schemas");
        var edges = schemaNodes.ToDictionary(
            entry => entry.Key,
            entry => References(entry.Value?.ToJsonString() ?? string.Empty),
            StringComparer.Ordinal);

        var reachable = Closure(References(tree.ToJsonString()), edges);
        foreach (var id in Closure(roots, edges).Where(id => !reachable.Contains(id)))
        {
            document.Definitions.Remove(id);
        }
    }

    private static IEnumerable<string> IdsOf(JsonSchema schema, OpenApiDocument document)
    {
        foreach (var candidate in new[] { schema, schema.Item })
        {
            var target = candidate?.Reference ?? candidate;
            if (target is null)
            {
                continue;
            }

            foreach (var (name, definition) in document.Definitions)
            {
                if (ReferenceEquals(definition, target))
                {
                    yield return name;
                }
            }
        }
    }

    private static HashSet<string> References(string json) =>
        [.. Reference().Matches(json).Select(m => Uri.UnescapeDataString(m.Groups[1].Value))];

    private static HashSet<string> Closure(IEnumerable<string> roots, Dictionary<string, HashSet<string>> edges)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(roots);
        while (pending.TryPop(out var id))
        {
            if (!seen.Add(id) || !edges.TryGetValue(id, out var next))
            {
                continue;
            }

            foreach (var child in next)
            {
                pending.Push(child);
            }
        }

        return seen;
    }

    [GeneratedRegex("\"#/components/schemas/([^\"]+)\"")]
    private static partial Regex Reference();
}
