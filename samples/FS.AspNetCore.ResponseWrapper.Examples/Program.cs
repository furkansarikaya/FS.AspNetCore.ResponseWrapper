using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Examples;
using FS.AspNetCore.ResponseWrapper.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddResponseWrapper(options =>
{
    options.EnableQueryStatistics = builder.Environment.IsDevelopment();

    // Paths that are never wrapped.
    options.ExcludedPaths = ["/health"];

    // "ResponseWrapper:ErrorFormat": "ProblemDetails" (appsettings or --ResponseWrapper:ErrorFormat=ProblemDetails)
    // writes errors as RFC 9457 problem details instead of the envelope.
    options.ErrorFormat = builder.Configuration.GetValue("ResponseWrapper:ErrorFormat", ErrorResponseFormat.Envelope);

    // An application exception: 422, its own message shown to the client, its own code.
    options.MapException<BusinessRuleValidationException>(StatusCodes.Status422UnprocessableEntity, exposeMessage: true);
});

var app = builder.Build();

// ResponseWrapper's IExceptionHandler turns exceptions into error envelopes (or problem details).
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapControllers();
app.MapMinimalApiExamples();
app.MapGet("/health", () => "ok");

app.Run();
