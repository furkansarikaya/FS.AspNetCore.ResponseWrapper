using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Filters;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FS.AspNetCore.ResponseWrapper.Tests.Endpoints;

public sealed class ResponseWrapperEndpointsTests
{
    private static readonly MethodInfo Handler = typeof(ResponseWrapperEndpointsTests).GetMethod(nameof(Handle), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ResponseWrapperOptions Defaults = new();

    private static string Handle() => "x";

    [Fact]
    public void IsWrapped_MinimalEndpointWithMarker_ReturnsTrue()
    {
        object[] metadata = [Handler, ResponseWrapperEndpointMetadata.Instance];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeTrue();
    }

    [Fact]
    public void IsWrapped_MinimalEndpointWithoutMarker_ReturnsFalse()
    {
        object[] metadata = [Handler];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_MarkerAndSkipAttribute_ReturnsFalse()
    {
        object[] metadata = [Handler, ResponseWrapperEndpointMetadata.Instance, new SkipApiResponseWrapperAttribute()];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_MvcApiController_ReturnsTrue()
    {
        object[] metadata = [new ApiControllerAttribute(), new ControllerActionDescriptor()];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeTrue();
    }

    [Fact]
    public void IsWrapped_MvcApiControllerWithSkipAttribute_ReturnsFalse()
    {
        object[] metadata = [new ApiControllerAttribute(), new SkipApiResponseWrapperAttribute()];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_MvcWithoutApiControllerAndWrapOnlyApiControllers_ReturnsFalse()
    {
        object[] metadata = [new RouteAttribute("plain")];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_MvcWithoutApiControllerAndWrapAllControllers_ReturnsTrue()
    {
        object[] metadata = [new RouteAttribute("plain")];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, new ResponseWrapperOptions { WrapOnlyApiControllers = false });

        wrapped.ShouldBeTrue();
    }

    [Fact]
    public void IsWrapped_MvcEndpointWithMarkerButNoApiController_UsesMvcRules()
    {
        object[] metadata = [ResponseWrapperEndpointMetadata.Instance, new ControllerActionDescriptor()];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, Defaults);

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_RazorPageWithWrapAllControllers_ReturnsFalse()
    {
        object[] metadata = [new PageActionDescriptor()];

        var wrapped = ResponseWrapperEndpoints.IsWrapped(metadata, new ResponseWrapperOptions { WrapOnlyApiControllers = false });

        wrapped.ShouldBeFalse();
    }

    [Fact]
    public void IsWrapped_Endpoint_UsesItsMetadata()
    {
        var endpoint = new Endpoint(null, new EndpointMetadataCollection(Handler, ResponseWrapperEndpointMetadata.Instance), "x");

        var wrapped = ResponseWrapperEndpoints.IsWrapped(endpoint, Defaults);

        wrapped.ShouldBeTrue();
    }

    [Fact]
    public void IsWrapped_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => ResponseWrapperEndpoints.IsWrapped((IEnumerable<object>)null!, Defaults));
        Should.Throw<ArgumentNullException>(() => ResponseWrapperEndpoints.IsWrapped([], null!));
        Should.Throw<ArgumentNullException>(() => ResponseWrapperEndpoints.IsWrapped((Endpoint)null!, Defaults));
    }

    [Theory]
    [InlineData("/api/demo", "/api/demo/user", true)]
    [InlineData("/api/demo/", "/api/demo/user", true)]
    [InlineData("/api/demo//", "/api/demo/user", true)]
    [InlineData("/api/demo/", "/api/demo", true)]
    [InlineData("/API/Demo/", "/api/demo/user", true)]
    [InlineData("/api/demo/", "/api/demonstration", false)]
    [InlineData("/api/demo", "/api", false)]
    [InlineData("/", "/", true)]
    [InlineData("/", "/api", false)]
    public void IsExcludedPath_TrailingSlashEntry_MatchesLikeEntryWithoutSlash(string excluded, string path, bool expected)
    {
        var options = new ResponseWrapperOptions { ExcludedPaths = [excluded] };

        var isExcluded = ResponseWrapperEndpoints.IsExcludedPath(new PathString(path), options);

        isExcluded.ShouldBe(expected);
    }
}
