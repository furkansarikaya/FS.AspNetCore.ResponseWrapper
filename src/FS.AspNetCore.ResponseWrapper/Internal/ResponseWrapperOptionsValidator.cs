using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Fails application startup on configuration that would otherwise fail on the first request.
/// </summary>
internal sealed class ResponseWrapperOptionsValidator : IValidateOptions<ResponseWrapperOptions>
{
    public ValidateOptionsResult Validate(string? name, ResponseWrapperOptions options)
    {
        var failures = new List<string>();

        foreach (var path in options.ExcludedPaths)
        {
            if (string.IsNullOrEmpty(path) || path[0] != '/')
            {
                failures.Add($"ExcludedPaths entry '{path}' must start with '/'.");
            }
        }

        if (options.EnableCorrelationId && string.IsNullOrWhiteSpace(options.CorrelationIdHeaderName))
        {
            failures.Add("CorrelationIdHeaderName is required when EnableCorrelationId is true.");
        }

        if (options.ExcludedTypes.Any(t => t is null))
        {
            failures.Add("ExcludedTypes must not contain null.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
