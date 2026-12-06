using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.OpenApi;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// Removes the schema components the generator described only for responses that were replaced by an envelope
/// (a page type that is now <c>{ items }</c>, the CLR shape of <c>ApiResponse&lt;T&gt;</c> and the metadata types it
/// pulls in, ProblemDetails once errors are the envelope). Only components reachable from a replaced response and from
/// nothing else are removed; every other component is left alone.
/// </summary>
internal static partial class ComponentPruner
{
    public static void Prune(OpenApiDocument document, IReadOnlySet<string> replaced)
    {
        if (replaced.Count == 0 || document.Components?.Schemas is not { Count: > 0 } schemas)
        {
            return;
        }

        var tree = JsonNode.Parse(Serialize(document))!.AsObject();
        if (tree["components"] is not JsonObject components || components["schemas"] is not JsonObject schemaNodes)
        {
            return;
        }

        components.Remove("schemas");
        var edges = schemaNodes.ToDictionary(
            entry => entry.Key,
            entry => References(entry.Value?.ToJsonString() ?? string.Empty),
            StringComparer.Ordinal);

        var reachable = Closure(References(tree.ToJsonString()), edges);
        var candidates = Closure(replaced, edges);
        foreach (var id in candidates.Where(id => !reachable.Contains(id)))
        {
            schemas.Remove(id);
        }
    }

    private static string Serialize(OpenApiDocument document)
    {
        using var text = new StringWriter();
        document.SerializeAsV3(new OpenApiJsonWriter(text));
        return text.ToString();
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

    [GeneratedRegex("\"" + "#/components/schemas/([^\"]+)\"")]
    private static partial Regex Reference();
}
