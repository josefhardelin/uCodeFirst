using uCodeFirst.DataTypes;

namespace uCodeFirst.Discovery;

internal sealed record DocumentTypeDefinition(
    Type ClrType,
    bool IsElement,
    Guid Key,
    string Alias,
    string Name,
    string? Icon,
    string? Color,
    string? Description,
    bool AllowedAtRoot,
    string? Folder,
    string? DefaultTemplate,
    IReadOnlyList<Type> AllowedChildTypes,
    IReadOnlyList<PropertyDefinition> Properties,
    IReadOnlyList<Guid> CompositionKeys,
    bool VariesByCulture,
    bool IsContainer,
    bool PreventCleanup = false,
    int? KeepAllVersionsNewerThanDays = null,
    int? KeepLatestVersionPerDayForDays = null,
    IReadOnlyList<PropertyGroupDeclaration>? GroupDeclarations = null);

internal sealed record PropertyDefinition(
    string Alias,
    string Name,
    string GroupName,
    int SortOrder,
    bool Mandatory,
    string? Description,
    DataTypeBase DataType,
    bool VariesByCulture,
    string? TabName = null,
    string? MandatoryMessage = null,
    string? ValidationRegex = null,
    string? ValidationRegexMessage = null,
    bool LabelOnTop = false,
    Guid? Key = null);

// One [PropertyGroup] declaration on a type — overrides for the tab/group (Name, Tab) its properties use.
// Null members mean "not specified": SyncEngine falls back to the defaults described on PropertyGroupAttribute.
internal sealed record PropertyGroupDeclaration(
    string Name,
    string? Tab,
    string? Alias,
    int? SortOrder,
    bool? IsGroup);
