using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Exceptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.FieldSelection;

/// <summary>
/// A parsed <c>?fields=</c> list as a tree of JSON property names, matched case-insensitively. A name whose node has no
/// children selects the whole value; a parent selected on its own wins over paths below it.
/// </summary>
internal sealed class FieldTree
{
    private readonly Dictionary<string, FieldTree?> _children = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Parses comma-separated dotted paths; throws <see cref="BadRequestException"/> for malformed or over-limit input.</summary>
    public static FieldTree Parse(IEnumerable<string> values, string parameterName, int maxFields, int maxDepth)
    {
        var root = new FieldTree();
        var count = 0;
        foreach (var value in values)
        {
            foreach (var path in value.Split(','))
            {
                if (++count > maxFields)
                {
                    throw new BadRequestException($"'{parameterName}' can list at most {maxFields} fields.");
                }

                root.Add(path.Trim(), parameterName, maxDepth);
            }
        }

        return root;
    }

    /// <summary>
    /// Removes unselected properties in place; arrays apply the selection to every element. Metadata properties
    /// (names starting with <c>$</c>, such as the <c>$type</c> discriminator) are always kept.
    /// </summary>
    public void Apply(JsonNode? node)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var element in array)
                {
                    Apply(element);
                }

                break;

            case JsonObject obj:
                foreach (var name in obj.Select(p => p.Key).ToList())
                {
                    if (!_children.TryGetValue(name, out var child))
                    {
                        // System.Text.Json metadata ($type, $id, $ref) describes the object itself and is kept.
                        if (!name.StartsWith('$'))
                        {
                            obj.Remove(name);
                        }
                    }
                    else
                    {
                        child?.Apply(obj[name]);
                    }
                }

                break;
        }
    }

    private void Add(string path, string parameterName, int maxDepth)
    {
        var segments = path.Split('.');
        if (segments.Length > maxDepth)
        {
            throw new BadRequestException($"'{parameterName}' paths can be at most {maxDepth} levels deep: '{path}'.");
        }

        if (segments.Any(s => s.Length == 0 || s.Any(char.IsWhiteSpace)))
        {
            throw new BadRequestException($"'{parameterName}' contains an invalid field path: '{path}'.");
        }

        var node = this;
        for (var i = 0; i < segments.Length; i++)
        {
            var last = i == segments.Length - 1;
            if (node._children.TryGetValue(segments[i], out var child))
            {
                if (child is null)
                {
                    return; // The whole value is already selected.
                }

                if (last)
                {
                    node._children[segments[i]] = null;
                    return;
                }

                node = child;
            }
            else if (last)
            {
                node._children[segments[i]] = null;
            }
            else
            {
                child = new FieldTree();
                node._children[segments[i]] = child;
                node = child;
            }
        }
    }
}
