using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using uCodeFirst.Discovery;
using uCodeFirst.Importer.USync;
using uCodeFirst.Sync;
using uCodeFirst.Validation;
using Umbraco.Cms.Core;
using PropertyGroupType = Umbraco.Cms.Core.Models.PropertyGroupType;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Infrastructure.Serialization;

namespace uCodeFirst.Importer.Verification;

/// <summary>
/// Checks an import offline: compiles the generated files, runs uCodeFirst's own scanner and pre-flight validation
/// over them, and compares every scanned definition with the uSync files it came from — the settings, properties,
/// tab/group layout and data type configuration sync would otherwise report as changes. Not a substitute for an
/// empty dry-run plan against a copy of the real database, but it catches what the import itself got wrong.
/// </summary>
/// <param name="Findings">Every difference found; empty when the output reproduces uSync.</param>
/// <param name="ContentTypes">How many content types were scanned from the compiled output.</param>
/// <param name="Properties">How many properties those declare.</param>
/// <param name="DataTypes">How many distinct data types those use.</param>
/// <param name="DictionaryItems">How many dictionary items (leaves and parents) the output declares.</param>
/// <param name="Templates">How many templates the output declares.</param>
internal sealed record VerificationResult(IReadOnlyList<string> Findings, int ContentTypes, int Properties, int DataTypes, int DictionaryItems = 0, int Templates = 0);

internal static class RoundTripVerifier
{
    private static readonly IConfigurationEditorJsonSerializer Serializer =
        new SystemTextConfigurationEditorJsonSerializer(new DefaultJsonSerializerEncoderFactory());

    /// <param name="outputFolder">The import's output.</param>
    /// <param name="contentTypes">The uSync content types the output should declare — every one must be found.</param>
    /// <param name="dataTypes">All uSync data types.</param>
    /// <param name="dictionaryItems">All uSync dictionary items — the output must declare each, under the same parent.</param>
    /// <param name="templates">All uSync templates — the output must declare each, with the same key and master.</param>
    public static VerificationResult Verify(
        string outputFolder,
        IReadOnlyList<USyncContentType> contentTypes,
        IReadOnlyList<USyncDataType> dataTypes,
        IReadOnlyList<USyncDictionaryItem>? dictionaryItems = null,
        IReadOnlyList<USyncTemplate>? templates = null)
    {
        // Its own context per run, so verifying twice in one process (tests do) doesn't collide on the assembly
        // name. Anything else it needs — uCodeFirst's attribute types above all — still resolves from the default
        // context, so the scanner recognises the attributes.
        var loadContext = new AssemblyLoadContext("uCodeFirst.ImportVerification", isCollectible: true);
        try
        {
            return Verify(outputFolder, contentTypes, dataTypes, dictionaryItems, templates, loadContext);
        }
        finally
        {
            loadContext.Unload();
        }
    }

    private static VerificationResult Verify(
        string outputFolder,
        IReadOnlyList<USyncContentType> contentTypes,
        IReadOnlyList<USyncDataType> dataTypes,
        IReadOnlyList<USyncDictionaryItem>? dictionaryItems,
        IReadOnlyList<USyncTemplate>? templates,
        AssemblyLoadContext loadContext)
    {
        var findings = new List<string>();
        var assembly = Compile(outputFolder, loadContext, findings);
        if (assembly is null)
            return new VerificationResult(findings, 0, 0, 0);

        var scanner = new DocumentTypeScanner();
        var definitions = scanner.Scan([assembly]);
        var dictionaryDefinitions = scanner.ScanDictionaryItems([assembly]);
        var templateDefinitions = scanner.ScanTemplates([assembly]);
        var scannedKeys = definitions.Select(d => d.Key).ToHashSet();
        foreach (var missing in contentTypes.Where(c => !scannedKeys.Contains(c.Key)))
            findings.Add($"{missing.Alias}: no [DocumentType]/[ElementType] with key {missing.Key} was found in the output.");
        findings.AddRange(new PreFlightValidator().Validate(definitions, dictionaryDefinitions: dictionaryDefinitions, templateDefinitions: templateDefinitions).Select(e => $"pre-flight: {e}"));
        var declaredDictionaryItems = CompareDictionary(dictionaryDefinitions, dictionaryItems ?? [], findings);
        CompareTemplates(templateDefinitions, templates ?? [], findings);

        var uSyncByKey = contentTypes.ToDictionary(c => c.Key);
        var keyByClrType = definitions.ToDictionary(d => d.ClrType, d => d.Key);
        foreach (var definition in definitions)
        {
            if (!uSyncByKey.TryGetValue(definition.Key, out var contentType))
            {
                findings.Add($"{definition.Alias}: key {definition.Key} isn't a uSync content type.");
                continue;
            }

            CompareType(definition, contentType, keyByClrType, findings);
            CompareProperties(definition, contentType, findings);
        }

        CompareDataTypes(definitions, dataTypes, findings);
        return new VerificationResult(
            findings,
            definitions.Count,
            definitions.Sum(d => d.Properties.Count),
            definitions.SelectMany(d => d.Properties).Select(p => p.DataType.GetDescriptor().Key).Distinct().Count(),
            declaredDictionaryItems,
            templateDefinitions.Count);
    }

    // Sync creates a missing template keyed by its declared GUID, with the declared master wired into its Layout
    // line, so the output has to declare every uSync template with the same key and master.
    private static void CompareTemplates(IReadOnlyList<TemplateDefinition> declared, IReadOnlyList<USyncTemplate> expected, List<string> findings)
    {
        var byAlias = declared.GroupBy(d => d.Alias, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var masterAlias = declared.ToDictionary(d => d.Member, d => d.Alias);

        foreach (var template in expected)
        {
            if (!byAlias.TryGetValue(template.Alias, out var code))
            {
                findings.Add($"template: '{template.Alias}' isn't declared in code.");
                continue;
            }

            if (code.Key != template.Key)
                findings.Add($"template: '{template.Alias}' has key {code.Key} in code, {template.Key} in uSync.");

            var master = code.Master is not null ? masterAlias.GetValueOrDefault(code.Master) : null;
            if (!string.Equals(master, template.ParentAlias, StringComparison.OrdinalIgnoreCase))
                findings.Add($"template: '{template.Alias}' has master '{master ?? "(none)"}' in code, '{template.ParentAlias ?? "(none)"}' in uSync.");
        }

        var expectedAliases = expected.Select(t => t.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var extra in byAlias.Keys.Where(a => !expectedAliases.Contains(a)))
            findings.Add($"template: '{extra}' is declared in code but isn't in uSync.");
    }

    // Sync creates a missing item under the parent its declaration implies, keyed by its declared GUID, and leaves
    // existing ones alone, so the output has to declare every uSync item — as a field or as a parent class — under the
    // same parent and with the same key.
    private static int CompareDictionary(IReadOnlyList<DictionaryItemDefinition> declared, IReadOnlyList<USyncDictionaryItem> expected, List<string> findings)
    {
        var byItemKey = new Dictionary<string, (string? Parent, Guid Key)>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in declared)
        {
            string? parent = null;
            foreach (var container in definition.ParentChain)
            {
                byItemKey.TryAdd(container.ItemKey, (parent, container.Key));
                parent = container.ItemKey;
            }

            byItemKey.TryAdd(definition.ItemKey, (parent, definition.Key));
        }

        foreach (var item in expected)
        {
            if (!byItemKey.TryGetValue(item.ItemKey, out var code))
                findings.Add($"dictionary: '{item.ItemKey}' isn't declared in code.");
            else if (!string.Equals(code.Parent, item.ParentItemKey, StringComparison.OrdinalIgnoreCase))
                findings.Add($"dictionary: '{item.ItemKey}' is under '{code.Parent ?? "(root)"}' in code, '{item.ParentItemKey ?? "(root)"}' in uSync.");
            else if (code.Key != item.Key)
                findings.Add($"dictionary: '{item.ItemKey}' has key {code.Key} in code, {item.Key} in uSync.");
        }

        var expectedKeys = expected.Select(i => i.ItemKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var extra in byItemKey.Keys.Where(k => !expectedKeys.Contains(k)))
            findings.Add($"dictionary: '{extra}' is declared in code but isn't in uSync.");

        return byItemKey.Count;
    }

    private static Assembly? Compile(string outputFolder, AssemblyLoadContext loadContext, List<string> findings)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = Directory.EnumerateFiles(outputFolder, "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), parseOptions, path))
            .ToList();

        // A framework-dependent app's trusted platform assemblies are the framework plus everything in its deps.json —
        // which, through uCodeFirst, includes the Umbraco assemblies the models compile against. A host with other
        // deps (a test runner) may lack those, so whatever sits next to uCodeFirst.dll is added too.
        var uCodeFirstFolder = Path.GetDirectoryName(typeof(DocumentTypeScanner).Assembly.Location)!;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Concat(Directory.EnumerateFiles(uCodeFirstFolder, "*.dll"))
            .Where(IsManagedAssembly)
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "uCodeFirst.ImportVerification",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            findings.AddRange(errors.Take(25).Select(e => $"compile: {e}"));
            if (errors.Count > 25)
                findings.Add($"compile: ... and {errors.Count - 25} more errors.");
            return null;
        }

        // The import itself can cause these: nullability mismatches (the models compile with nullable enabled) and
        // members hiding a base model's without "new" (or with a redundant one).
        findings.AddRange(result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Warning && (d.Id.StartsWith("CS86", StringComparison.Ordinal) || d.Id is "CS0108" or "CS0109"))
            .Select(d => $"compile: {d}"));

        stream.Position = 0;
        return loadContext.LoadFromStream(stream);
    }

    private static bool IsManagedAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            return reader.HasMetadata;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void CompareType(
        DocumentTypeDefinition definition,
        USyncContentType contentType,
        IReadOnlyDictionary<Type, Guid> keyByClrType,
        List<string> findings)
    {
        void Check<T>(string field, T actual, T expected)
        {
            if (!EqualityComparer<T>.Default.Equals(actual, expected))
                findings.Add($"{contentType.Alias}: {field} is '{actual}' in code, '{expected}' in uSync.");
        }

        Check("alias", definition.Alias, contentType.Alias);
        Check("name", definition.Name, contentType.Name);
        Check("icon", (definition.Icon ?? "icon-document") + (definition.Color is null ? "" : " " + definition.Color), contentType.Icon ?? "");
        Check("description", definition.Description ?? "", contentType.Description ?? "");
        Check("is element", definition.IsElement, contentType.IsElement);
        Check("allowed at root", definition.AllowedAtRoot, contentType.AllowAtRoot);
        Check("varies by culture", definition.VariesByCulture, contentType.VariesByCulture);
        Check("list view", definition.IsContainer ? Constants.DataTypes.Guids.ListViewContentGuid : Guid.Empty, contentType.ListView);
        Check("folder", definition.Folder ?? "", contentType.Folder ?? "");
        if (!contentType.IsElement)
        {
            Check("default template", definition.DefaultTemplate ?? "", contentType.DefaultTemplate ?? "");
            Check("prevent cleanup", definition.PreventCleanup, contentType.PreventCleanup);
            Check("keep all versions newer than days", definition.KeepAllVersionsNewerThanDays, contentType.KeepAllVersionsNewerThanDays);
            Check("keep latest version per day for days", definition.KeepLatestVersionPerDayForDays, contentType.KeepLatestVersionPerDayForDays);
        }

        Check("compositions", Keys(definition.CompositionKeys), Keys(contentType.Compositions.Select(c => c.Key)));
        Check("allowed children",
            Keys(definition.AllowedChildTypes.Select(t => keyByClrType.TryGetValue(t, out var key) ? key : Guid.Empty)),
            Keys(contentType.AllowedChildren.Select(c => c.Key)));
    }

    private static string Keys(IEnumerable<Guid> keys) => string.Join(", ", keys.Order());

    private static void CompareProperties(DocumentTypeDefinition definition, USyncContentType contentType, List<string> findings)
    {
        var layout = ContentTypeLayout.Resolve(definition.Properties, definition.GroupDeclarations, existing: null);
        var declared = definition.Properties.ToDictionary(p => p.Alias, StringComparer.OrdinalIgnoreCase);

        foreach (var expected in contentType.Properties)
        {
            if (!declared.TryGetValue(expected.Alias, out var actual))
            {
                findings.Add($"{contentType.Alias}.{expected.Alias}: not declared in code.");
                continue;
            }

            void Check<T>(string field, T a, T e)
            {
                if (!EqualityComparer<T>.Default.Equals(a, e))
                    findings.Add($"{contentType.Alias}.{expected.Alias}: {field} is '{a}' in code, '{e}' in uSync.");
            }

            Check("name", actual.Name, expected.Name);
            Check("description", actual.Description ?? "", expected.Description ?? "");
            Check("mandatory", actual.Mandatory, expected.Mandatory);
            Check("mandatory message", actual.MandatoryMessage ?? "", expected.MandatoryMessage ?? "");
            Check("validation regex", actual.ValidationRegex ?? "", expected.ValidationRegex ?? "");
            Check("validation regex message", actual.ValidationRegexMessage ?? "", expected.ValidationRegexMessage ?? "");
            Check("label on top", actual.LabelOnTop, expected.LabelOnTop);
            Check("sort order", actual.SortOrder, expected.SortOrder);
            Check("varies by culture", actual.VariesByCulture, expected.VariesByCulture);
            Check("data type", actual.DataType.GetDescriptor().Key, expected.DataTypeKey);
            if (expected.Key != Guid.Empty)
                Check("key", actual.Key, (Guid?)expected.Key);

            var target = contentType.Container(expected.ContainerAlias);
            var resolved = layout.ContainerFor(actual);
            Check("container", Describe(resolved), target is null ? "(none)" : Describe(target, contentType));
            if (resolved is not null && target is not null && contentType.ParentOf(target) is { } parent)
            {
                var parentAlias = resolved.Alias.Contains('/') ? resolved.Alias[..resolved.Alias.LastIndexOf('/')] : null;
                var resolvedParent = layout.Containers.FirstOrDefault(c => c.Alias == parentAlias);
                Check("container's tab", Describe(resolvedParent), Describe(parent, contentType));
            }
        }

        foreach (var extra in definition.Properties.Where(p => contentType.Properties.All(e => !string.Equals(e.Alias, p.Alias, StringComparison.OrdinalIgnoreCase))))
            findings.Add($"{contentType.Alias}.{extra.Alias}: declared in code but not in uSync.");
    }

    private static string Describe(ResolvedContainer? container) =>
        container is null ? "(none)" : $"{container.Type} '{container.Name}' ({container.Alias}, sort {container.SortOrder})";

    private static string Describe(USyncContainer container, USyncContentType contentType) =>
        $"{(container.IsTab && contentType.ParentOf(container) is null ? PropertyGroupType.Tab : PropertyGroupType.Group)} '{container.Name}' ({container.Alias}, sort {container.SortOrder})";

    private static void CompareDataTypes(IReadOnlyList<DocumentTypeDefinition> definitions, IReadOnlyList<USyncDataType> dataTypes, List<string> findings)
    {
        var uSyncByKey = dataTypes.ToDictionary(d => d.Key);
        var used = definitions.SelectMany(d => d.Properties).Select(p => p.DataType)
            .GroupBy(d => d.GetDescriptor().Key)
            .Select(g => g.First());

        foreach (var dataType in used)
        {
            var descriptor = dataType.GetDescriptor();
            if (!uSyncByKey.TryGetValue(descriptor.Key, out var expected))
            {
                findings.Add($"data type '{descriptor.Name}' ({descriptor.Key}) isn't in uSync.");
                continue;
            }

            EditorRecipe recipe;
            try
            {
                recipe = dataType.BuildRecipe(descriptor.Key, descriptor.Name);
            }
            catch (Exception ex)
            {
                findings.Add($"data type '{descriptor.Name}': building its recipe failed — {ex.Message}");
                continue;
            }

            var label = $"data type '{expected.Name}'";
            if (recipe.Name != expected.Name)
                findings.Add($"{label}: name is '{recipe.Name}' in code.");
            if (recipe.EditorAlias != expected.EditorAlias)
                findings.Add($"{label}: editor is '{recipe.EditorAlias}' in code, '{expected.EditorAlias}' in uSync.");
            if ((recipe.EditorUiAlias ?? "") != (expected.EditorUiAlias ?? ""))
                findings.Add($"{label}: editor UI is '{recipe.EditorUiAlias}' in code, '{expected.EditorUiAlias}' in uSync.");

            JsonNode? expectedConfig;
            try
            {
                expectedConfig = JsonNode.Parse(expected.ConfigJson);
            }
            catch (JsonException)
            {
                findings.Add($"{label}: uSync configuration isn't valid JSON.");
                continue;
            }

            var actualConfig = JsonNode.Parse(Serializer.Serialize(recipe.ConfigData));
            if (!JsonNode.DeepEquals(actualConfig, expectedConfig))
                findings.Add($"{label}: configuration {actualConfig?.ToJsonString()} in code, {expectedConfig?.ToJsonString()} in uSync.");
        }
    }
}
