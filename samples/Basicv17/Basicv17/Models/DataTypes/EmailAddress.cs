using uCodeFirst.Attributes;
using uCodeFirst.DataTypes.Bases;

namespace Basicv17.Models.DataTypes;

// Demonstrates PassThroughDataType: any property editor uCodeFirst has no typed base for (a package's
// editor, your own, or — as here — a core one) is declared by its editor aliases plus its configuration
// as raw JSON, e.g. pasted from a uSync data type's <Config> block. Used by Person.Email.
[DataType("Email Address", Guid = "3d8c7f0e-5b7a-4f63-9a43-2c1e8b6d9f20")]
public sealed class EmailAddress : PassThroughDataType
{
    public override string EditorAlias => "Umbraco.EmailAddress";
    public override string EditorUiAlias => "Umb.PropertyEditorUi.EmailAddress";

    // The email editor has no settings; a configured editor would return its JSON object here, e.g.
    // """{ "multiple": false, "validationLimit": { "min": 0, "max": 1 } }""".
    public override string? Configuration => null;
}
