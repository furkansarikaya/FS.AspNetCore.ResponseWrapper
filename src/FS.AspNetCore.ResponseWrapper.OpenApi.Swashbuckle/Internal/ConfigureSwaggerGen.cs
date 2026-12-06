using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>Adds the filters to <see cref="SwaggerGenOptions"/>; Swashbuckle builds the filter from DI.</summary>
internal sealed class ConfigureSwaggerGen : IConfigureOptions<SwaggerGenOptions>
{
    public void Configure(SwaggerGenOptions options)
    {
        options.OperationFilter<ResponseWrapperOperationFilter>();
        options.DocumentFilter<ComponentPruningDocumentFilter>();
    }
}
