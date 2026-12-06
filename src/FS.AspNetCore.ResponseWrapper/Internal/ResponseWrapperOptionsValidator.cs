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

        if (options.ExcludedPaths is null)
        {
            failures.Add("ExcludedPaths must not be null.");
        }
        else if (options.ExcludedPaths.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("ExcludedPaths must not contain null, empty or whitespace entries.");
        }
        else
        {
            foreach (var path in options.ExcludedPaths)
            {
                if (path[0] != '/')
                {
                    failures.Add($"ExcludedPaths entry '{path}' must start with '/'.");
                }
            }
        }

        // Each entry is read from every request's headers; a blank name would fail every request instead of startup.
        if (options.EchoedRequestHeaders is null)
        {
            failures.Add("EchoedRequestHeaders must not be null.");
        }
        else if (options.EchoedRequestHeaders.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("EchoedRequestHeaders must not contain null, empty or whitespace entries.");
        }

        if (options.EnableCorrelationId && string.IsNullOrWhiteSpace(options.CorrelationIdHeaderName))
        {
            failures.Add("CorrelationIdHeaderName is required when EnableCorrelationId is true.");
        }

        if (options.ExcludedTypes is null)
        {
            failures.Add("ExcludedTypes must not be null.");
        }
        else if (options.ExcludedTypes.Any(t => t is null))
        {
            failures.Add("ExcludedTypes must not contain null.");
        }

        // Hooks run on every wrapped request; a null list or entry would fail each of them instead of startup.
        CheckHooks(options.ResponseEnrichers, nameof(ResponseWrapperOptions.ResponseEnrichers), failures);
        CheckHooks(options.MetadataProviders, nameof(ResponseWrapperOptions.MetadataProviders), failures);
        CheckHooks(options.ResponseTransformers, nameof(ResponseWrapperOptions.ResponseTransformers), failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void CheckHooks<T>(List<T>? hooks, string name, List<string> failures)
        where T : class
    {
        if (hooks is null)
        {
            failures.Add($"{name} must not be null.");
        }
        else if (hooks.Contains(null!))
        {
            failures.Add($"{name} must not contain null.");
        }
    }
}
