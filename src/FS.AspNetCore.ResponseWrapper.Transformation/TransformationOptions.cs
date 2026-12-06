namespace FS.AspNetCore.ResponseWrapper.Transformation;

/// <summary>
/// Field selection settings. Masking needs no options: it is active for every <see cref="MaskAttribute"/> once the
/// package is registered.
/// </summary>
public sealed class TransformationOptions
{
    /// <summary>
    /// Lets clients ask for a subset of <c>data</c> with <c>?fields=id,name,address.city</c>. Default: <c>false</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Paths are comma-separated, dotted for nested objects, and match the serialized (JSON) property names
    /// case-insensitively. Arrays apply the selection to each element; a page keeps <c>metadata.pagination</c> and the
    /// selection applies to each item. Masked properties stay masked.
    /// </para>
    /// <para>
    /// Unknown fields are ignored, because a field can be legitimately absent (a <c>null</c> omitted by the serializer,
    /// a derived type). Malformed paths (empty segments, whitespace) and lists over <see cref="MaxSelectedFields"/> or
    /// <see cref="MaxFieldDepth"/> are rejected with 400 <c>BAD_REQUEST</c>. An empty parameter returns every field.
    /// </para>
    /// </remarks>
    public bool EnableFieldSelection { get; set; }

    /// <summary>Query parameter that carries the field list. Default: <c>fields</c>.</summary>
    public string FieldSelectionParameterName { get; set; } = "fields";

    /// <summary>Most paths a request may list (repeated parameters count together). Default: 50.</summary>
    public int MaxSelectedFields { get; set; } = 50;

    /// <summary>Most segments in one path (<c>a.b.c</c> is 3). Default: 5.</summary>
    public int MaxFieldDepth { get; set; } = 5;
}
