using System.Reflection;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Discovery;
using uCodeFirst.Sync;

namespace uCodeFirst.Validation;

internal sealed class PreFlightValidator
{
    public IReadOnlyList<string> Validate(
        IReadOnlyList<DocumentTypeDefinition> definitions,
        IReadOnlyList<MediaTypeDefinition>? mediaDefinitions = null,
        IReadOnlyList<DictionaryItemDefinition>? dictionaryDefinitions = null,
        IReadOnlyList<LanguageSetDefinition>? languageSetDefinitions = null,
        IReadOnlyList<TemplateDefinition>? templateDefinitions = null,
        IReadOnlyList<SeedContentDefinition>? seedContentDefinitions = null)
    {
        var errors = new List<string>();
        var aliasByType = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var keyByType = new Dictionary<Guid, Type>();

        foreach (var def in definitions)
        {
            if (aliasByType.TryGetValue(def.Alias, out var conflicting))
                errors.Add($"Duplicate alias '{def.Alias}': '{def.ClrType.FullName}' and '{conflicting.FullName}'.");
            else
                aliasByType[def.Alias] = def.ClrType;

            if (keyByType.TryGetValue(def.Key, out var conflictingKey))
                errors.Add($"Duplicate GUID '{def.Key}': '{def.ClrType.FullName}' and '{conflictingKey.FullName}'.");
            else
                keyByType[def.Key] = def.ClrType;

            var propAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in def.Properties)
            {
                if (!propAliases.Add(prop.Alias))
                    errors.Add($"Duplicate property alias '{prop.Alias}' on '{def.ClrType.FullName}'.");
            }
        }

        ValidatePropertyKeys(
            definitions.Select(d => (d.ClrType, d.Properties))
                .Concat((mediaDefinitions ?? []).Select(d => (d.ClrType, d.Properties))),
            errors);

        var scannedKeys = definitions.Select(d => d.Key).ToHashSet();

        // Validate AllowedChildren references
        foreach (var def in definitions)
        {
            foreach (var childType in def.AllowedChildTypes)
            {
                var childAttr = childType.GetCustomAttribute<DocumentTypeAttribute>();
                if (childAttr is null)
                    errors.Add($"[AllowedChildren] on '{def.ClrType.FullName}' references '{childType.FullName}' which has no [DocumentType] attribute.");
                else if (!scannedKeys.Contains(childAttr.Key))
                    errors.Add($"[AllowedChildren] on '{def.ClrType.FullName}' references '{childType.FullName}' which was not discovered in the scanned assembly set.");
            }
        }

        // Validate culture-varying properties only exist on culture-varying content/element types
        foreach (var def in definitions)
        {
            if (def.VariesByCulture)
                continue;

            foreach (var prop in def.Properties)
            {
                if (prop.VariesByCulture)
                    errors.Add($"Property '{prop.Alias}' on '{def.ClrType.FullName}' has VariesByCulture: true, but '{def.ClrType.FullName}' has VariesByCulture: false.");
            }
        }

        // Validate block types in [BlockListDataType] and [BlockGridDataType] properties
        foreach (var def in definitions)
        {
            foreach (var prop in def.Properties)
            {
                BlockDefinition[]? blocks = prop.DataType switch
                {
                    BlockListDataType bl => bl.Blocks,
                    BlockGridDataType bg => bg.Blocks,
                    _ => null
                };

                if (blocks is null)
                    continue;

                foreach (var blockType in BlockConfiguration.ElementTypes(blocks).Distinct())
                {
                    var elemAttr = blockType.GetCustomAttribute<ElementTypeAttribute>();
                    if (elemAttr is null)
                        errors.Add($"[{prop.DataType.GetType().Name}] on '{def.ClrType.FullName}.{prop.Alias}' references '{blockType.FullName}' which has no [ElementType] attribute.");
                    else if (!scannedKeys.Contains(elemAttr.Key))
                        errors.Add($"[{prop.DataType.GetType().Name}] on '{def.ClrType.FullName}.{prop.Alias}' references '{blockType.FullName}' which was not discovered in the scanned assembly set.");
                }

                if (prop.DataType is BlockGridDataType grid)
                {
                    errors.AddRange(BlockConfiguration.Problems(grid.Blocks, grid.BlockGroups ?? [])
                        .Select(problem => $"[{prop.DataType.GetType().Name}] on '{def.ClrType.FullName}.{prop.Alias}': {problem}"));
                }
            }
        }

        // Validate document-type references in [ContentPicker]/[MultiNodeTreePicker]-backed properties:
        // AllowedContentTypes filters on both, plus DynamicRoot query steps on MultiNodeTreePicker.
        foreach (var def in definitions)
        {
            foreach (var prop in def.Properties)
            {
                var referencedTypes = new List<Type>();

                switch (prop.DataType)
                {
                    case ContentPickerDataType cp:
                        referencedTypes.AddRange(cp.AllowedContentTypes);
                        break;
                    case MultiNodeTreePickerDataType mntp:
                        referencedTypes.AddRange(mntp.AllowedContentTypes);
                        if (mntp.DynamicRoot is not null)
                        {
                            foreach (var step in mntp.DynamicRoot.QuerySteps)
                                referencedTypes.AddRange(step.DocumentTypes);
                        }
                        break;
                }

                foreach (var referencedType in referencedTypes)
                {
                    var docTypeAttr = referencedType.GetCustomAttribute<DocumentTypeAttribute>();
                    if (docTypeAttr is null)
                        errors.Add($"[{prop.DataType.GetType().Name}] on '{def.ClrType.FullName}.{prop.Alias}' references '{referencedType.FullName}' which has no [DocumentType] attribute.");
                    else if (!scannedKeys.Contains(docTypeAttr.Key))
                        errors.Add($"[{prop.DataType.GetType().Name}] on '{def.ClrType.FullName}.{prop.Alias}' references '{referencedType.FullName}' which was not discovered in the scanned assembly set.");
                }
            }
        }

        // Validate composition keys
        var defByKey = new Dictionary<Guid, DocumentTypeDefinition>();
        foreach (var d in definitions)
            defByKey.TryAdd(d.Key, d);
        foreach (var def in definitions)
        {
            foreach (var compKey in def.CompositionKeys)
            {
                if (!scannedKeys.Contains(compKey))
                {
                    var compInterface = def.ClrType.GetInterfaces()
                        .FirstOrDefault(i =>
                        {
                            var a = i.GetCustomAttribute<CompositionTypeAttribute>();
                            return a?.Key == compKey;
                        });
                    var compSourceName = compInterface?.FullName ?? def.ClrType.BaseType?.FullName;
                    errors.Add($"'{def.ClrType.FullName}' uses composition '{compSourceName ?? compKey.ToString()}' which was not discovered in the scanned assembly set.");
                    continue;
                }

                // A base-class composition (`class Author : Person`) must compose a class of the
                // same kind — a [DocumentType] composing an [ElementType] base (or vice versa) fails
                // in Umbraco anyway, but this catches it before ever touching the database.
                if (def.ClrType.BaseType == defByKey[compKey].ClrType && defByKey[compKey].IsElement != def.IsElement)
                {
                    var defKind = def.IsElement ? "[ElementType]" : "[DocumentType]";
                    var compKind = defByKey[compKey].IsElement ? "[ElementType]" : "[DocumentType]";
                    errors.Add($"'{def.ClrType.FullName}' ({defKind}) composes '{def.ClrType.BaseType!.FullName}' ({compKind}) via inheritance, but composition requires both to be the same kind.");
                }
            }
        }

        // [CompositionOf] interfaces must point at a code-first class this scan knows about — otherwise the
        // scanner silently can't resolve the composition key, and implementing classes would lose it.
        var reportedCompositionOf = new HashSet<Type>();
        foreach (var def in definitions)
        {
            foreach (var iface in def.ClrType.GetInterfaces())
            {
                var target = iface.GetCustomAttribute<CompositionOfAttribute>()?.Type;
                if (target is null || !reportedCompositionOf.Add(iface))
                    continue;

                var targetKey = target.GetCustomAttribute<DocumentTypeAttribute>()?.Key ?? target.GetCustomAttribute<ElementTypeAttribute>()?.Key;
                if (targetKey is null)
                    errors.Add($"[CompositionOf] on '{iface.FullName}' references '{target.FullName}' which has no [DocumentType] or [ElementType] attribute.");
                else if (!scannedKeys.Contains(targetKey.Value))
                    errors.Add($"[CompositionOf] on '{iface.FullName}' references '{target.FullName}' which was not discovered in the scanned assembly set.");
            }
        }

        foreach (var def in definitions)
        {
            ValidateGroupDeclarations(def.ClrType, def.Properties, def.GroupDeclarations, errors);
            ValidateUngrouped(def.ClrType, def.Properties, errors);
        }

        if (mediaDefinitions is { Count: > 0 })
        {
            ValidateMediaTypes(mediaDefinitions, errors);
            foreach (var def in mediaDefinitions)
            {
                ValidateGroupDeclarations(def.ClrType, def.Properties, def.GroupDeclarations, errors);
                ValidateUngrouped(def.ClrType, def.Properties, errors);
            }
        }

        if (dictionaryDefinitions is { Count: > 0 })
            ValidateDictionaryItems(dictionaryDefinitions, errors);

        if (languageSetDefinitions is { Count: > 0 })
            ValidateLanguages(languageSetDefinitions, errors);

        if (templateDefinitions is { Count: > 0 })
            ValidateTemplates(templateDefinitions, errors);

        if (seedContentDefinitions is { Count: > 0 })
            ValidateSeedContent(seedContentDefinitions, scannedKeys, errors);

        return errors;
    }

    // [Group(Groups.None)] means "in no container", so it can't also name a tab to nest in.
    private static void ValidateUngrouped(Type type, IReadOnlyList<PropertyDefinition> properties, List<string> errors)
    {
        foreach (var property in properties.Where(p => string.IsNullOrEmpty(p.GroupName) && p.TabName is not null))
            errors.Add($"Property '{property.Alias}' on '{type.FullName}' has [Group(Groups.None, Tab = \"{property.TabName}\")] — a property in no group can't be in a tab; give the group a name.");
    }

    // A [PropertyGroup] declaration only tweaks a tab/group the type's own properties already use (matched by
    // Name + Tab, like [Group]); one that matches nothing is almost certainly a typo or a leftover.
    private static void ValidateGroupDeclarations(
        Type type,
        IReadOnlyList<PropertyDefinition> properties,
        IReadOnlyList<PropertyGroupDeclaration>? declarations,
        List<string> errors)
    {
        if (declarations is not { Count: > 0 })
            return;

        var topLevel = properties.Where(p => !ContentTypeLayout.IsUngrouped(p)).Select(p => p.TabName ?? p.GroupName).ToHashSet(StringComparer.Ordinal);
        var tabs = properties.Where(p => p.TabName is not null).Select(p => p.TabName!).ToHashSet(StringComparer.Ordinal);
        var nested = properties.Where(p => p.TabName is not null).Select(p => (p.TabName!, p.GroupName)).ToHashSet();
        var seen = new HashSet<(string?, string)>();

        foreach (var declaration in declarations)
        {
            var label = declaration.Tab is null ? $"'{declaration.Name}'" : $"'{declaration.Name}' (Tab = '{declaration.Tab}')";

            if (!seen.Add((declaration.Tab, declaration.Name)))
                errors.Add($"[PropertyGroup] {label} is declared more than once on '{type.FullName}'.");

            var used = declaration.Tab is null ? topLevel.Contains(declaration.Name) : nested.Contains((declaration.Tab, declaration.Name));
            if (!used)
                errors.Add($"[PropertyGroup] {label} on '{type.FullName}' doesn't match any tab/group its properties use via [Group].");

            if (declaration.Tab is null && declaration.IsGroup == true && tabs.Contains(declaration.Name))
                errors.Add($"[PropertyGroup] '{declaration.Name}' on '{type.FullName}' sets IsGroup = true, but other groups are nested in it via [Group(Tab = \"{declaration.Name}\")] — only a tab can contain groups.");
        }
    }

    // Only one enum may carry [Languages]. Fallback/DefaultLanguage cross-references are boxed
    // `object` on the attributes (an enum type can't otherwise reference "itself" as a parameter
    // type), so they're validated here against the declaring enum rather than by the compiler.
    private static void ValidateLanguages(IReadOnlyList<LanguageSetDefinition> definitions, List<string> errors)
    {
        if (definitions.Count > 1)
        {
            var names = string.Join(", ", definitions.Select(d => d.EnumType.FullName));
            errors.Add($"[Languages] is declared on {definitions.Count} enums ({names}); only one is allowed.");
            return;
        }

        var def = definitions[0];

        if (def.DefaultMember is null)
        {
            var raw = def.EnumType.GetCustomAttribute<LanguagesAttribute>()!.DefaultLanguage;
            errors.Add($"[Languages] on '{def.EnumType.FullName}' has DefaultLanguage '{raw}' which is not a member of that enum.");
        }
        else if (!def.DefaultMember.IsDefined(typeof(LanguageAttribute)))
        {
            errors.Add($"[Languages] on '{def.EnumType.FullName}' has DefaultLanguage '{def.DefaultMember.Name}' which has no [Language] attribute.");
        }

        var memberByIsoCode = new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in def.Languages)
        {
            if (memberByIsoCode.TryGetValue(lang.IsoCode, out var conflicting))
                errors.Add($"Duplicate language ISO code '{lang.IsoCode}': '{def.EnumType.FullName}.{lang.Member.Name}' and '{def.EnumType.FullName}.{conflicting.Name}'.");
            else
                memberByIsoCode[lang.IsoCode] = lang.Member;

            var rawFallback = lang.Member.GetCustomAttribute<LanguageAttribute>()!.Fallback;
            if (rawFallback is not null && lang.Fallback is null)
                errors.Add($"[Language] on '{def.EnumType.FullName}.{lang.Member.Name}' has Fallback '{rawFallback}' which is not a member of the same enum.");
            else if (lang.Fallback is not null && !lang.Fallback.IsDefined(typeof(LanguageAttribute)))
                errors.Add($"[Language] on '{def.EnumType.FullName}.{lang.Member.Name}' has Fallback '{lang.Fallback.Name}' which has no [Language] attribute.");
        }

        var languageByMember = def.Languages.ToDictionary(l => l.Member);
        foreach (var lang in def.Languages)
        {
            var visited = new HashSet<FieldInfo> { lang.Member };
            var current = lang.Fallback;

            while (current is not null && languageByMember.TryGetValue(current, out var currentLang))
            {
                if (!visited.Add(current))
                {
                    errors.Add($"[Language] fallback chain starting at '{def.EnumType.FullName}.{lang.Member.Name}' contains a cycle.");
                    break;
                }

                current = currentLang.Fallback;
            }
        }
    }

    // A property type's key is unique across the whole database, not just its content type.
    private static void ValidatePropertyKeys(IEnumerable<(Type ClrType, IReadOnlyList<PropertyDefinition> Properties)> types, List<string> errors)
    {
        var ownerByKey = new Dictionary<Guid, string>();
        foreach (var (clrType, properties) in types)
        {
            foreach (var prop in properties)
            {
                if (prop.Key is not { } key)
                    continue;

                var origin = $"'{clrType.FullName}.{prop.Alias}'";
                if (ownerByKey.TryGetValue(key, out var existing))
                    errors.Add($"Duplicate property GUID '{key}': {origin} and {existing}.");
                else
                    ownerByKey[key] = origin;
            }
        }
    }

    // Unlike [Languages], any number of enums may carry [Template]-decorated members, so there's
    // no "only one enum allowed" check here. Master cross-references are boxed `object` on the
    // attribute (an enum type can't otherwise reference "itself" as a parameter type), so they're
    // validated here against the declaring enum rather than by the compiler.
    private static void ValidateTemplates(IReadOnlyList<TemplateDefinition> definitions, List<string> errors)
    {
        var memberByAlias = new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
        var memberByKey = new Dictionary<Guid, FieldInfo>();
        foreach (var def in definitions)
        {
            if (memberByAlias.TryGetValue(def.Alias, out var conflicting))
                errors.Add($"Duplicate template alias '{def.Alias}': '{def.Member.DeclaringType?.FullName}.{def.Member.Name}' and '{conflicting.DeclaringType?.FullName}.{conflicting.Name}'.");
            else
                memberByAlias[def.Alias] = def.Member;

            if (memberByKey.TryGetValue(def.Key, out var conflictingKey))
                errors.Add($"Duplicate template GUID '{def.Key}': '{def.Member.DeclaringType?.FullName}.{def.Member.Name}' and '{conflictingKey.DeclaringType?.FullName}.{conflictingKey.Name}'.");
            else
                memberByKey[def.Key] = def.Member;

            var rawMaster = def.Member.GetCustomAttribute<TemplateAttribute>()!.Master;
            if (rawMaster is not null && def.Master is null)
                errors.Add($"[Template] on '{def.Member.DeclaringType?.FullName}.{def.Member.Name}' has Master '{rawMaster}' which is not a const string field of the same class.");
            else if (def.Master is not null && !def.Master.IsDefined(typeof(TemplateAttribute)))
                errors.Add($"[Template] on '{def.Member.DeclaringType?.FullName}.{def.Member.Name}' has Master '{def.Master.Name}' which has no [Template] attribute.");
        }

        var templateByMember = definitions.ToDictionary(d => d.Member);
        foreach (var def in definitions)
        {
            var visited = new HashSet<FieldInfo> { def.Member };
            var current = def.Master;

            while (current is not null && templateByMember.TryGetValue(current, out var currentDef))
            {
                if (!visited.Add(current))
                {
                    errors.Add($"[Template] master chain starting at '{def.Member.DeclaringType?.FullName}.{def.Member.Name}' contains a cycle.");
                    break;
                }

                current = currentDef.Master;
            }
        }
    }

    // Every node in Umbraco's dictionary tree — leaves and auto-created parents alike — shares one
    // flat ItemKey namespace, since lookups (GetDictionaryValue) are by key text with no path. Two
    // different fields or container classes producing the same key text would collide in Umbraco.
    // The same goes for GUIDs: each item is created with its declared key. Container classes with
    // the same key text are one item (they merge), so they must agree on its GUID.
    private static void ValidateDictionaryItems(IReadOnlyList<DictionaryItemDefinition> definitions, List<string> errors)
    {
        var ownerByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ownerByGuid = new Dictionary<Guid, string>();
        var containerGuids = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        void Claim(string itemKey, Guid key, string origin)
        {
            if (ownerByKey.TryGetValue(itemKey, out var existingOrigin))
                errors.Add($"Duplicate dictionary item key '{itemKey}': {origin} and {existingOrigin}.");
            else
                ownerByKey[itemKey] = origin;

            if (ownerByGuid.TryGetValue(key, out var existingGuidOrigin))
                errors.Add($"Duplicate dictionary item GUID '{key}': {origin} and {existingGuidOrigin}.");
            else
                ownerByGuid[key] = origin;
        }

        foreach (var def in definitions)
        {
            foreach (var container in def.ParentChain)
            {
                if (containerGuids.TryAdd(container.ItemKey, container.Key))
                    Claim(container.ItemKey, container.Key, $"container '{container.ItemKey}'");
                else if (containerGuids[container.ItemKey] != container.Key)
                    errors.Add($"Dictionary container '{container.ItemKey}' is declared with different GUIDs: '{containerGuids[container.ItemKey]}' and '{container.Key}'.");
            }

            Claim(def.ItemKey, def.Key, $"field '{def.Field.DeclaringType?.FullName}.{def.Field.Name}'");
        }
    }

    // DocumentType/Parent cross-references are raw CLR Types (see SeedContentDefinition), so — like
    // [AllowedChildren] — they're validated here via reflection rather than by the compiler. Parent
    // chain cycle detection mirrors [Template]'s Master-chain check above.
    private static void ValidateSeedContent(IReadOnlyList<SeedContentDefinition> definitions, HashSet<Guid> scannedDocumentTypeKeys, List<string> errors)
    {
        var keyByType = new Dictionary<Guid, Type>();
        var defByType = definitions.ToDictionary(d => d.ClrType);

        foreach (var def in definitions)
        {
            if (keyByType.TryGetValue(def.Key, out var conflicting))
                errors.Add($"Duplicate seed content GUID '{def.Key}': '{def.ClrType.FullName}' and '{conflicting.FullName}'.");
            else
                keyByType[def.Key] = def.ClrType;

            var docTypeAttr = def.DocumentType.GetCustomAttribute<DocumentTypeAttribute>();
            if (docTypeAttr is null)
                errors.Add($"[SeedContent] on '{def.ClrType.FullName}' references '{def.DocumentType.FullName}' which has no [DocumentType] attribute.");
            else if (!scannedDocumentTypeKeys.Contains(docTypeAttr.Key))
                errors.Add($"[SeedContent] on '{def.ClrType.FullName}' references '{def.DocumentType.FullName}' which was not discovered in the scanned assembly set.");

            if (def.Parent is not null && !defByType.ContainsKey(def.Parent))
                errors.Add($"[SeedContent] on '{def.ClrType.FullName}' has Parent '{def.Parent.FullName}' which has no [SeedContent] attribute.");
        }

        foreach (var def in definitions)
        {
            var visited = new HashSet<Type> { def.ClrType };
            var current = def.Parent;

            while (current is not null && defByType.TryGetValue(current, out var currentDef))
            {
                if (!visited.Add(current))
                {
                    errors.Add($"[SeedContent] Parent chain starting at '{def.ClrType.FullName}' contains a cycle.");
                    break;
                }

                current = currentDef.Parent;
            }
        }
    }

    private static void ValidateMediaTypes(IReadOnlyList<MediaTypeDefinition> definitions, List<string> errors)
    {
        var aliasByType = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var keyByType = new Dictionary<Guid, Type>();

        foreach (var def in definitions)
        {
            if (aliasByType.TryGetValue(def.Alias, out var conflicting))
                errors.Add($"Duplicate media type alias '{def.Alias}': '{def.ClrType.FullName}' and '{conflicting.FullName}'.");
            else
                aliasByType[def.Alias] = def.ClrType;

            if (keyByType.TryGetValue(def.Key, out var conflictingKey))
                errors.Add($"Duplicate media type GUID '{def.Key}': '{def.ClrType.FullName}' and '{conflictingKey.FullName}'.");
            else
                keyByType[def.Key] = def.ClrType;

            var propAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in def.Properties)
            {
                if (!propAliases.Add(prop.Alias))
                    errors.Add($"Duplicate property alias '{prop.Alias}' on media type '{def.ClrType.FullName}'.");
            }
        }

        var scannedKeys = definitions.Select(d => d.Key).ToHashSet();

        foreach (var def in definitions)
        {
            foreach (var childType in def.AllowedChildTypes)
            {
                var childAttr = childType.GetCustomAttribute<MediaTypeAttribute>();
                if (childAttr is null)
                    errors.Add($"[AllowedChildren] on media type '{def.ClrType.FullName}' references '{childType.FullName}' which has no [MediaType] attribute.");
                else if (!scannedKeys.Contains(childAttr.Key))
                    errors.Add($"[AllowedChildren] on media type '{def.ClrType.FullName}' references '{childType.FullName}' which was not discovered in the scanned assembly set.");
            }

            if (def.ParentKey is not null && def.Folder is not null)
                errors.Add($"Media type '{def.ClrType.FullName}' declares both a parent (via inheritance from '{def.ClrType.BaseType?.FullName}') and a Folder ('{def.Folder}') — a media type can only have one.");
        }
    }
}
