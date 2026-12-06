// Package smoke test: one app that installs every package from the packed .nupkg files, starts on a free port and
// checks a wrapped response and the generated OpenAPI document. Exit code 0 = packages work for a real consumer.
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Extensions;
using FS.AspNetCore.ResponseWrapper.OpenApi;
using FS.AspNetCore.ResponseWrapper.OpenApi.Scalar;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddResponseWrapperDefaults();
builder.Services.AddOpenApi();
builder.Services.AddResponseWrapperOpenApi();

var app = builder.Build();
app.UseResponseWrapperDefaults();
app.MapOpenApi();
app.MapResponseWrapperScalar();
app.MapGet("/ping", () => new Pong("pong")).WithResponseWrapper();

await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
using var http = new HttpClient { BaseAddress = new Uri(address) };

using var ping = JsonDocument.Parse(await http.GetStringAsync("/ping"));
Check(ping.RootElement.GetProperty("success").GetBoolean(), "/ping is not a success envelope");
Check(ping.RootElement.GetProperty("data").GetProperty("value").GetString() == "pong", "/ping data changed");

var document = await http.GetStringAsync("/openapi/v1.json");
Check(document.Contains("ApiResponseOfPong", StringComparison.Ordinal), "OpenAPI document has no envelope schema");

await app.StopAsync();
Console.WriteLine("Package smoke test passed.");
return 0;

static void Check(bool condition, string message)
{
    if (!condition)
    {
        Console.Error.WriteLine($"Package smoke test failed: {message}");
        Environment.Exit(1);
    }
}

/// <summary>Ping reply.</summary>
public sealed record Pong(string Value);
