using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FS.AspNetCore.ResponseWrapper.Examples;

/// <summary>Minimal API examples: a wrapped group, typed results and <see cref="Result{T}"/>.</summary>
public static class MinimalApiEndpoints
{
    private static readonly string[] Summaries = ["Freezing", "Mild", "Warm", "Scorching"];

    public static void MapMinimalApiExamples(this IEndpointRouteBuilder app)
    {
        // Every endpoint in the group returns the ApiResponse<T> envelope.
        var forecasts = app.MapGroup("/minimal/forecasts").WithResponseWrapper();

        // Plain object → { success: true, data: [...] }
        forecasts.MapGet("/", (IResponseContext context) =>
        {
            context.Message = "Forecasts loaded";
            return Enumerable.Range(1, 3).Select(Create).ToArray();
        });

        // Typed results keep their status and headers; NotFound becomes an error envelope.
        forecasts.MapGet("/{day:int}", Results<Ok<WeatherForecast>, NotFound> (int day) =>
            day is >= 1 and <= 7 ? TypedResults.Ok(Create(day)) : TypedResults.NotFound());

        forecasts.MapPost("/", (WeatherForecast forecast) =>
            TypedResults.Created($"/minimal/forecasts/{forecast.Date.DayNumber}", forecast));

        // Opt a single endpoint out of the group.
        forecasts.MapGet("/raw", () => Create(1)).SkipResponseWrapper();

        // Result<T> needs no filter: success → envelope, failure → error envelope with the error's status.
        app.MapGet("/minimal/results/{day:int}", Result<WeatherForecast> (int day) =>
            day is >= 1 and <= 7
                ? Result<WeatherForecast>.Success(Create(day)).WithMessage("Forecast found")
                : Error.NotFound($"No forecast for day {day}", "FORECAST_NOT_FOUND"));
    }

    private static WeatherForecast Create(int day) => new()
    {
        Date = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(day)),
        TemperatureC = 10 + (day * 3),
        Summary = Summaries[day % Summaries.Length],
    };
}
