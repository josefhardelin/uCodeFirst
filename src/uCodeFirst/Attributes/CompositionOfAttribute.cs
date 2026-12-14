namespace uCodeFirst.Attributes;

/// <summary>
/// Marks an interface as the composition "face" of a <see cref="DocumentTypeAttribute"/> or
/// <see cref="ElementTypeAttribute"/> class: any other code-first class implementing the interface composes
/// that class's content type. This is the shape ModelsBuilder generates for a content type that is used as a
/// composition (<c>IPerson</c> + <c>Person</c>), and the way to compose a type that is <em>also</em> used on its
/// own (as a page, or as a block) — which a <see cref="CompositionTypeAttribute"/> interface can't be.
/// </summary>
/// <remarks>
/// <code>
/// [CompositionOf(typeof(Person))]
/// public interface IPerson { string? JobTitle { get; } }
///
/// [DocumentType("Person", Guid = "...")]
/// public class Person : PublishedContentModel, IPerson { [TextString] public string? JobTitle => ...; }
///
/// [DocumentType("Author", Guid = "...")]
/// public class Author : PublishedContentModel, IPerson { public string? JobTitle => ...; } // composes Person
/// </code>
/// The interface carries no data-type attributes of its own: the target class declares the properties, and
/// implementing classes skip the interface's properties when scanning their own.
/// </remarks>
[AttributeUsage(AttributeTargets.Interface, AllowMultiple = false, Inherited = false)]
public sealed class CompositionOfAttribute : Attribute
{
    /// <param name="type">The <see cref="DocumentTypeAttribute"/>/<see cref="ElementTypeAttribute"/> class this interface stands in for.</param>
    public CompositionOfAttribute(Type type) => Type = type;

    /// <summary>The <see cref="DocumentTypeAttribute"/>/<see cref="ElementTypeAttribute"/> class this interface stands in for.</summary>
    public Type Type { get; }
}
