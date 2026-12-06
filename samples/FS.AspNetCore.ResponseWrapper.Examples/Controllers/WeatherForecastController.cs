using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.Examples.Controllers;

[ApiController]
[Route("[controller]")]
public class WeatherForecastController : ControllerBase
{
    private static readonly string[] Summaries =
    [
        "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching",
    ];

    /// <summary>
    /// A plain object: wrapped as <c>data</c>. Its <c>IHasMessage</c>, <c>IHasStatusCode</c> and <c>IHasMetadata</c>
    /// values are copied to the envelope.
    /// </summary>
    [HttpGet]
    public ActionResult<WeatherForecastResponse> Get() => new WeatherForecastResponse
    {
        Items = [.. Enumerable.Range(1, 5).Select(Create)],
        StatusCode = "FORECAST_READY",
        Message = "Five-day forecast",
        Metadata = new Dictionary<string, object> { ["source"] = "sample", ["days"] = 5 },
    };

    /// <summary>A page: <c>data</c> becomes <c>{ items }</c>, the paging values go to <c>metadata.pagination</c>.</summary>
    [HttpGet("paged")]
    public ActionResult<PagedResult<WeatherForecast>> Paged(int page = 1, int pageSize = 3)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 7);
        const int total = 7;
        var totalPages = (total + pageSize - 1) / pageSize;
        return new PagedResult<WeatherForecast>
        {
            Items = [.. Enumerable.Range(1, total).Skip((page - 1) * pageSize).Take(pageSize).Select(Create)],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = totalPages,
            HasNextPage = page < totalPages,
            HasPreviousPage = page > 1,
        };
    }

    /// <summary>An expected outcome as a <see cref="Result{T}"/>: success → envelope, failure → error with its status.</summary>
    [HttpGet("{day:int}")]
    public Result<WeatherForecast> GetDay(int day) =>
        day is >= 1 and <= 7
            ? Result<WeatherForecast>.Success(Create(day)).WithMessage("Forecast found")
            : Error.NotFound($"No forecast for day {day}", "FORECAST_NOT_FOUND");

    /// <summary>Exceptions for unexpected states, each turned into an error response by the exception handler.</summary>
    [HttpGet("errors/{kind}")]
    public IActionResult Fail(string kind) => kind switch
    {
        "not-found" => throw new NotFoundException("Forecast", 42),
        "business" => throw new BusinessException("Forecasts for past dates cannot be changed", "PAST_DATE"),
        "validation" => throw new ValidationException(new Dictionary<string, string[]>
        {
            ["day"] = ["Day must be between 1 and 7."],
        }),
        "rule" => throw new BusinessRuleValidationException("Only seven days can be forecast", "FORECAST_RANGE"),
        _ => throw new InvalidOperationException("Internal details never reach the client"),
    };

    private static WeatherForecast Create(int day) => new()
    {
        Date = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(day)),
        TemperatureC = -5 + (day * 4),
        Summary = Summaries[day % Summaries.Length],
    };
}
