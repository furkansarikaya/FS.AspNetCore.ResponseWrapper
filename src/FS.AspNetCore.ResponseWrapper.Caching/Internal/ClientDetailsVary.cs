using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Net.Http.Headers;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// The request values the core writes into <c>metadata.additional</c> when the application opts in
/// (<see cref="ResponseWrapperOptions.IncludeUserAgent"/>, <see cref="ResponseWrapperOptions.IncludeRequestSize"/>,
/// <see cref="ResponseWrapperOptions.EchoedRequestHeaders"/>, <see cref="ResponseWrapperOptions.IncludeClientIp"/>).
/// A hit does not rebuild <c>additional</c>, so the cache key varies on these values: one client's details are never
/// replayed to another. Built once from the options.
/// </summary>
/// <param name="Headers">Request headers whose values appear in the envelope.</param>
/// <param name="ClientIp">The client IP address appears in the envelope.</param>
internal sealed record ClientDetailsVary(string[] Headers, bool ClientIp)
{
    public static readonly ClientDetailsVary None = new([], ClientIp: false);

    public static ClientDetailsVary From(ResponseWrapperOptions options)
    {
        var headers = new List<string>();
        if (options.IncludeUserAgent)
        {
            headers.Add(HeaderNames.UserAgent);
        }

        if (options.IncludeRequestSize)
        {
            headers.Add(HeaderNames.ContentLength);
        }

        headers.AddRange(options.EchoedRequestHeaders.Where(h => !string.IsNullOrEmpty(h)));
        return headers.Count == 0 && !options.IncludeClientIp ? None : new ClientDetailsVary([.. headers], options.IncludeClientIp);
    }
}
