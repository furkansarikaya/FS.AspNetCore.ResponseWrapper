using FS.AspNetCore.ResponseWrapper.Exceptions;

namespace FS.AspNetCore.ResponseWrapper.Examples;

/// <summary>
/// An application exception with its own error code. <c>Program.cs</c> maps it with
/// <c>options.MapException&lt;BusinessRuleValidationException&gt;(422, exposeMessage: true)</c>.
/// </summary>
public sealed class BusinessRuleValidationException(string message, string errorCode)
    : ApplicationExceptionBase(message, errorCode);
