using System.Text;
using FS.AspNetCore.ResponseWrapper.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;

namespace FS.AspNetCore.ResponseWrapper.Tests.Filters;

public sealed class CustomExportResultTests
{
    private static ActionContext NewContext()
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        return new ActionContext(http, new RouteData(), new ActionDescriptor());
    }

    [Fact]
    public async Task ExecuteResultAsync_FileNameWithSpaces_QuotesFileName()
    {
        var context = NewContext();
        var result = new CustomExportResult([1], "monthly report.csv", "text/csv");

        await result.ExecuteResultAsync(context);

        context.HttpContext.Response.Headers.ContentDisposition.ToString()
            .ShouldStartWith("attachment; filename=\"monthly report.csv\"");
    }

    [Fact]
    public async Task ExecuteResultAsync_ContentDispositionAlreadySet_ReplacesHeader()
    {
        var context = NewContext();
        context.HttpContext.Response.Headers.ContentDisposition = "inline";
        var result = new CustomExportResult([1], "a.csv", "text/csv");

        await result.ExecuteResultAsync(context);

        context.HttpContext.Response.Headers.ContentDisposition.Count.ShouldBe(1);
        context.HttpContext.Response.Headers.ContentDisposition.ToString().ShouldStartWith("attachment; filename=a.csv");
    }

    [Fact]
    public async Task ExecuteResultAsync_Data_WritesBodyAndContentType()
    {
        var context = NewContext();
        var result = new CustomExportResult(Encoding.UTF8.GetBytes("x,y"), "a.csv", "text/csv");

        await result.ExecuteResultAsync(context);

        context.HttpContext.Response.ContentType.ShouldBe("text/csv");
        ((MemoryStream)context.HttpContext.Response.Body).ToArray().ShouldBe(Encoding.UTF8.GetBytes("x,y"));
    }
}
