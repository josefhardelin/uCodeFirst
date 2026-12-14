using System.Reflection;

namespace uCodeFirst.Discovery;

// ParentChain is ordered outermost-to-innermost, excluding the top-level (non-nested) declaring
// type — each entry is a real parent DictionaryItem: its resolved key (the class's
// [DictionaryItem(Alias = ...)] override if set, else its C# name) and its Umbraco key.
internal sealed record DictionaryItemDefinition(
    FieldInfo Field,
    string ItemKey,
    Guid Key,
    IReadOnlyList<DictionaryParentDefinition> ParentChain);

internal sealed record DictionaryParentDefinition(string ItemKey, Guid Key);
