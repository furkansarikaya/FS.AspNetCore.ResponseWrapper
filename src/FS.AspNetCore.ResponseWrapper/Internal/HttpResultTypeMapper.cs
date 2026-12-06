using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Decorates MVC's <see cref="IActionResultTypeMapper"/> (the public extension point MVC uses to turn an action's
/// return value into an <see cref="IActionResult"/>) so an <see cref="IResult"/> becomes a
/// <see cref="HttpResultActionResult"/> whose result the wrapper filter can read. Every other value goes to the
/// application's mapper; when none was registered before <c>AddResponseWrapper</c>, the documented MVC conversion is
/// applied (<see cref="IConvertToActionResult"/>, else an <see cref="ObjectResult"/> with the declared type).
/// </summary>
internal sealed class HttpResultTypeMapper(IActionResultTypeMapper? inner) : IActionResultTypeMapper
{
    public Type GetResultDataType(Type returnType)
    {
        if (inner is not null)
        {
            return inner.GetResultDataType(returnType);
        }

        ArgumentNullException.ThrowIfNull(returnType);
        return returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ActionResult<>)
            ? returnType.GetGenericArguments()[0]
            : returnType;
    }

    public IActionResult Convert(object? value, Type returnType)
    {
        ArgumentNullException.ThrowIfNull(returnType);

        // Result / Result<T> are IResult too, but MVC must keep converting them through IConvertToActionResult.
        if (value is IResult httpResult and not IConvertToActionResult)
        {
            return new HttpResultActionResult(httpResult);
        }

        if (inner is not null)
        {
            return inner.Convert(value, returnType);
        }

        return value is IConvertToActionResult converter
            ? converter.Convert()
            : new ObjectResult(value) { DeclaredType = returnType };
    }
}
