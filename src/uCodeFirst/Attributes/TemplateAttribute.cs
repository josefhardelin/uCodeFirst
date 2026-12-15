namespace uCodeFirst.Attributes;

/// <summary>
/// Marks a <c>const string</c> field as a code-first Umbraco template. The field's own literal
/// value is the template's alias — matched verbatim against a document/element type's
/// DefaultTemplate, so there's no separate alias to keep in sync. Any number of classes may carry
/// <see cref="TemplateAttribute"/>-decorated fields, and a class can also hold unrelated consts.
/// Sync creates a missing template with <see cref="Guid"/> as its Umbraco key, so it matches the
/// key uSync exports for the same template.
/// </summary>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class TemplateAttribute : Attribute
{
    /// <summary>
    /// The sibling <c>const string</c> field (declared in the same class) that is this template's
    /// master/parent template — e.g. <c>Master: Layout</c>. Must itself carry
    /// <see cref="TemplateAttribute"/>. Leave unset for a top-level template.
    /// </summary>
    public string? Master { get; set; }

    /// <summary>Stable unique identifier, used as the Umbraco key when sync creates the template.</summary>
    public string Guid { get; set; } = "";

    /// <summary>The parsed <see cref="System.Guid"/> value of <see cref="Guid"/>.</summary>
    public System.Guid Key => System.Guid.Parse(Guid);
}
