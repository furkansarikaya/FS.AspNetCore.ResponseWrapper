using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;
using Microsoft.OpenApi;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

public sealed class ComponentPrunerTests
{
    // Bug: reachability was computed from the operations only, so a replaced component that a kept component (one no
    // operation references, e.g. added by an application's document transformer) still referenced was removed and the
    // document was left with a dangling $ref.
    [Fact]
    public void Prune_ReplacedComponentReferencedByKeptComponent_KeepsIt()
    {
        var document = Document();

        ComponentPruner.Prune(document, new HashSet<string>(StringComparer.Ordinal) { "ProblemDetails", "PageOfUser" });

        document.Components!.Schemas!.Keys.ShouldBe(["Extra", "ProblemDetails"], ignoreOrder: true);
    }

    [Fact]
    public void Prune_NothingReplaced_KeepsEveryComponent()
    {
        var document = Document();

        ComponentPruner.Prune(document, new HashSet<string>(StringComparer.Ordinal));

        document.Components!.Schemas!.Count.ShouldBe(3);
    }

    private static OpenApiDocument Document() => new()
    {
        Info = new OpenApiInfo { Title = "t", Version = "1" },
        Paths = [],
        Components = new OpenApiComponents
        {
            Schemas = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                ["Extra"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                    {
                        ["problem"] = new OpenApiSchemaReference("ProblemDetails"),
                    },
                },
                ["ProblemDetails"] = new OpenApiSchema { Type = JsonSchemaType.Object },
                ["PageOfUser"] = new OpenApiSchema { Type = JsonSchemaType.Object },
            },
        },
    };
}
