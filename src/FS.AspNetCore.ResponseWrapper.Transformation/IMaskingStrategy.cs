namespace FS.AspNetCore.ResponseWrapper.Transformation;

/// <summary>
/// Custom masking for <see cref="MaskAttribute"/>: <c>[Mask(typeof(MyStrategy))]</c>. The instance is taken from the
/// application's services when registered there, otherwise created once with its constructor dependencies resolved
/// from the services. One instance serves every request, so implementations must be thread-safe.
/// </summary>
public interface IMaskingStrategy
{
    /// <summary>Returns the masked form of <paramref name="value"/>. Never called for <c>null</c>; <c>null</c> is written as is.</summary>
    string Mask(string value);
}
