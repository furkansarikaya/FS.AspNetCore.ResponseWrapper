using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Masking;

/// <summary>
/// Wraps every MVC output formatter that can write objects without the masked JSON options in a
/// <see cref="MaskingOutputFormatter"/>. Post-configuration runs after <c>AddXmlSerializerFormatters()</c>,
/// <c>AddNewtonsoftJson()</c> and the application's own <c>Configure&lt;MvcOptions&gt;</c> calls.
/// </summary>
internal sealed class MaskingFormatterSetup(IOptions<MvcJsonOptions> jsonOptions) : IPostConfigureOptions<MvcOptions>
{
    public void PostConfigure(string? name, MvcOptions options)
    {
        var formatters = options.OutputFormatters;
        for (var i = 0; i < formatters.Count; i++)
        {
            if (!WritesMaskedOrNoObjects(formatters[i]))
            {
                formatters[i] = new MaskingOutputFormatter(formatters[i]);
            }
        }
    }

    /// <summary>
    /// MVC's JSON formatter on the masked options, formatters that write no object graph (strings, streams, no content),
    /// and formatters already wrapped.
    /// </summary>
    private bool WritesMaskedOrNoObjects(IOutputFormatter formatter) => formatter switch
    {
        // MVC copies the options into its formatter (to set an encoder); the copy keeps the masking resolver.
        SystemTextJsonOutputFormatter json =>
            ReferenceEquals(json.SerializerOptions.TypeInfoResolver, jsonOptions.Value.JsonSerializerOptions.TypeInfoResolver),
        StringOutputFormatter or StreamOutputFormatter or HttpNoContentOutputFormatter or MaskingOutputFormatter => true,
        _ => false,
    };
}
