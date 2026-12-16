using System.Text;
using uCodeFirst.Importer.Generation;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer;

/// <param name="SourceFolder">The uSync export (the folder holding <c>ContentTypes/</c> and <c>DataTypes/</c>, or its parent, e.g. <c>uSync/</c> with a <c>v17/</c> inside)
/// or the Umbraco Deploy export (<c>umbraco/Deploy</c> or its <c>Revision/</c>); see <see cref="ImportSource.Read"/>.</param>
/// <param name="ModelsFolder">ModelsBuilder's output folder (<c>SourceCodeManual</c>/<c>SourceCodeAuto</c> mode), e.g. <c>umbraco/models</c>.</param>
/// <param name="OutputFolder">Where to write <c>Models/</c> (templates included), <c>DataTypes/</c> and <c>Dictionary/</c>.</param>
/// <param name="DataTypesNamespace">Namespace for the generated data types; defaults to the base namespace + ".DataTypes", else the models' namespace + ".DataTypes".</param>
/// <param name="Overwrite">Allow writing into an output folder that already has files in it.</param>
/// <param name="DictionaryNamespace">Namespace for the generated dictionary keys class; defaults to the base namespace + ".Dictionary", else the models' namespace (usually already imported in views).</param>
/// <param name="BaseNamespace">Base namespace for everything written: models go in <c>.Models</c>, data types in <c>.DataTypes</c>
/// and dictionary keys in <c>.Dictionary</c> under it, unless their own namespace is given.</param>
/// <param name="ModelsNamespace">Namespace to move the models to; defaults to <c>BaseNamespace.Models</c>, else ModelsBuilder's.</param>
internal sealed record ImportOptions(
    string SourceFolder,
    string ModelsFolder,
    string OutputFolder,
    string? DataTypesNamespace = null,
    bool Overwrite = false,
    string? DictionaryNamespace = null,
    string? BaseNamespace = null,
    string? ModelsNamespace = null);

internal sealed record ImportResult(
    string OutputFolder,
    IReadOnlyList<USyncContentType> USyncContentTypes,
    IReadOnlyList<USyncDataType> USyncDataTypes,
    IReadOnlyList<USyncDictionaryItem> USyncDictionaryItems,
    IReadOnlyList<USyncTemplate> USyncTemplates,
    int DocumentTypes,
    int ElementTypes,
    int Properties,
    IReadOnlyList<GeneratedDataType> DataTypes,
    IReadOnlyList<string> ModelFilesWritten,
    IReadOnlyList<string> OtherModels,
    IReadOnlyList<string> ContentTypesWithoutModel,
    IReadOnlyList<string> StaleFiles,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Converts a uSync (or Umbraco Deploy) + ModelsBuilder site to uCodeFirst models. The ModelsBuilder files are kept as they are —
/// same class names and getters (and namespace, unless one is given), minus ModelsBuilder's tooling noise (<see cref="ModelsBuilderCleanup"/>) —
/// with uCodeFirst attributes added from uSync, sorted into Pages/, Elements/ and Compositions/ folders; the data
/// types the content types use are generated alongside, keyed by their existing GUIDs. Media/member models (and any
/// other file with no uSync content type behind it) are copied verbatim. Dictionary items become one
/// <c>[DictionaryItem]</c> keys class (keys and hierarchy; translations stay in the backoffice), and templates one
/// <c>[Template]</c> class next to the models (aliases, masters and keys; view content stays in Views/).
/// </summary>
internal static class Importer
{
    public static ImportResult Run(ImportOptions options)
    {
        var source = ImportSource.Read(options.SourceFolder);
        var (contentTypes, dataTypes, dictionaryItems, templates) = (source.ContentTypes, source.DataTypes, source.DictionaryItems, source.Templates);

        if (!Directory.Exists(options.ModelsFolder))
            throw new DirectoryNotFoundException($"Models folder not found: {options.ModelsFolder}");
        var contentTypesByAlias = contentTypes.ToDictionary(c => c.Alias, StringComparer.OrdinalIgnoreCase);
        var loaded = Directory.EnumerateFiles(options.ModelsFolder, "*.cs", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal)
            .Select(ModelFile.Load)
            .ToList();
        var modelClassNames = loaded.SelectMany(f => f.Models.Select(m => m.Name)).ToHashSet(StringComparer.Ordinal);
        var modelFiles = loaded.Select(f => f.WithText(ModelsBuilderCleanup.Clean(f.Text, modelClassNames))).ToList();

        var models = modelFiles.SelectMany(f => f.Models.Select(m => (File: f, Model: m)))
            .Where(x => contentTypesByAlias.ContainsKey(x.Model.Alias))
            .ToList();

        var sourceNamespace = models.Select(x => x.File.Namespace).FirstOrDefault(n => n is not null) ?? "Umbraco.Cms.Web.Common.PublishedModels";
        var modelsNamespace = options.ModelsNamespace ?? (options.BaseNamespace is { } @base ? @base + ".Models" : sourceNamespace);
        var dataTypesNamespace = options.DataTypesNamespace ?? (options.BaseNamespace ?? modelsNamespace) + ".DataTypes";
        var dictionaryNamespace = options.DictionaryNamespace ?? (options.BaseNamespace is { } baseNamespace ? baseNamespace + ".Dictionary" : modelsNamespace);

        var usedDataTypeKeys = models
            .SelectMany(x => contentTypesByAlias[x.Model.Alias].Properties)
            .Select(p => p.DataTypeKey)
            .ToHashSet();
        // What a typed Block List/Grid's typeof(...) points at: the element type's model, in the namespace it's written to.
        var elementClasses = new Dictionary<Guid, string>();
        foreach (var (file, model) in models.Where(x => contentTypesByAlias[x.Model.Alias].IsElement))
            elementClasses.TryAdd(contentTypesByAlias[model.Alias].Key, (file.Namespace is null || file.Namespace == sourceNamespace ? modelsNamespace : file.Namespace) + "." + model.Name);
        var generatedDataTypes = new DataTypeGenerator(dataTypesNamespace, modelFiles.FirstOrDefault()?.NewLine ?? "\n", elementClasses)
            .Generate(dataTypes.Where(d => usedDataTypeKeys.Contains(d.Key)));

        var newLine = modelFiles.FirstOrDefault()?.NewLine ?? "\n";
        var modelTypeNames = modelFiles.SelectMany(f => f.TypeNames).ToHashSet(StringComparer.Ordinal);
        var templateWarnings = new List<string>();
        // Lives next to the models, in their namespace, so DefaultTemplate: Templates.X needs no using.
        var generatedTemplates = new TemplateGenerator(modelsNamespace, modelTypeNames.Contains("Templates") ? "TemplateAliases" : "Templates", newLine)
            .Generate(templates, templateWarnings);

        var context = new ImportContext
        {
            ContentTypesByAlias = contentTypesByAlias,
            DataTypesByKey = generatedDataTypes.ToDictionary(d => d.Source.Key),
            ClassNameByAlias = models.ToDictionary(x => x.Model.Alias, x => x.Model.Name, StringComparer.OrdinalIgnoreCase),
            CompositionFaceByClass = CompositionFaces(models),
            ModelTypeNames = modelTypeNames,
            DataTypesNamespace = dataTypesNamespace,
            TemplateConstByAlias = generatedTemplates?.ConstByAlias ?? new Dictionary<string, string>(),
            StaticGetters = ModelFileRewriter.FindStaticGetters(modelFiles.Where(f => IsImported(f, contentTypesByAlias))),
        };
        context.Warnings.AddRange(source.Warnings);
        context.Warnings.AddRange(templateWarnings);

        var output = Path.GetFullPath(options.OutputFolder);
        var modelsOutput = Path.Combine(output, "Models");
        var dataTypesOutput = Path.Combine(output, "DataTypes");
        var existingFiles = Directory.Exists(output)
            ? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Select(Path.GetFullPath).ToHashSet()
            : [];
        if (existingFiles.Count > 0 && !options.Overwrite)
            throw new InvalidOperationException($"Output folder '{output}' isn't empty. Pass --overwrite to write into it anyway.");

        Directory.CreateDirectory(dataTypesOutput);
        var composedAliases = contentTypes.SelectMany(c => c.Compositions).Select(c => c.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (mediaTypeAliases, memberTypeAliases) = (source.MediaTypeAliases, source.MemberTypeAliases);
        var written = new HashSet<string>();

        var rewriter = new ModelFileRewriter(context);
        var modelFilesWritten = new List<string>();
        var copied = new List<string>();
        var modelOutputs = new List<(string Target, string Text, bool Bom)>();
        foreach (var file in modelFiles)
        {
            var imported = IsImported(file, contentTypesByAlias);
            var folder = imported
                ? ModelFolder(file.Models.First(m => contentTypesByAlias.ContainsKey(m.Alias)), contentTypesByAlias, composedAliases, context.CompositionFaceByClass)
                : file.Models.Any(m => mediaTypeAliases.Contains(m.Alias)) ? "Media"
                : file.Models.Any(m => memberTypeAliases.Contains(m.Alias)) ? "Members"
                : "";
            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(modelsOutput, folder)).FullName, file.OutputFileName);
            var text = imported ? rewriter.Rewrite(file) : CopiedHeader(file) + file.Text;
            modelOutputs.Add((target, ModelFile.WithNamespace(text, sourceNamespace, modelsNamespace), file.HasBom));
            (imported ? modelFilesWritten : copied).Add(Path.GetRelativePath(modelsOutput, target).Replace('\\', '/'));
        }

        var dictionaryCode = new DictionaryGenerator(dictionaryNamespace, newLine: modelFiles.FirstOrDefault()?.NewLine ?? "\n")
            .Generate(dictionaryItems, context.Warnings);

        // Last, so names are shortened against the final namespaces and usings.
        var simplified = TypeNameSimplifier.Simplify(
            modelOutputs.Select(m => m.Text).Concat(generatedDataTypes.Select(d => d.Code)).ToList(),
            [dictionaryCode ?? "", generatedTemplates?.Code ?? ""]);
        foreach (var ((target, _, bom), text) in modelOutputs.Zip(simplified))
        {
            Write(target, text, bom);
            written.Add(target);
        }

        generatedDataTypes = generatedDataTypes.Zip(simplified.Skip(modelOutputs.Count), (d, code) => d with { Code = code }).ToList();
        foreach (var dataType in generatedDataTypes)
        {
            var target = Path.Combine(dataTypesOutput, dataType.ClassName + ".cs");
            Write(target, dataType.Code, bom: false);
            written.Add(target);
        }
        if (dictionaryCode is not null)
        {
            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(output, "Dictionary")).FullName, "DictionaryKeys.cs");
            Write(target, dictionaryCode, bom: false);
            written.Add(target);
        }

        if (generatedTemplates is not null)
        {
            var target = Path.Combine(Directory.CreateDirectory(modelsOutput).FullName, generatedTemplates.ClassName + ".cs");
            Write(target, generatedTemplates.Code, bom: false);
            written.Add(target);
        }

        var importedTypes = models.Select(x => contentTypesByAlias[x.Model.Alias]).DistinctBy(c => c.Key).ToList();
        return new ImportResult(
            OutputFolder: output,
            USyncContentTypes: contentTypes,
            USyncDataTypes: dataTypes,
            USyncDictionaryItems: dictionaryItems,
            USyncTemplates: templates,
            DocumentTypes: importedTypes.Count(c => !c.IsElement),
            ElementTypes: importedTypes.Count(c => c.IsElement),
            Properties: importedTypes.Sum(c => c.Properties.Count),
            DataTypes: generatedDataTypes,
            ModelFilesWritten: modelFilesWritten,
            OtherModels: copied,
            ContentTypesWithoutModel: contentTypes.Where(c => !context.ClassNameByAlias.ContainsKey(c.Alias)).Select(c => c.Alias).ToList(),
            StaleFiles: existingFiles.Where(f => !written.Contains(f)).Select(f => Path.GetRelativePath(output, f)).Order().ToList(),
            Warnings: context.Warnings);
    }

    // ModelsBuilderCleanup removed the "<auto-generated>" header; this says where the file came from instead.
    private static string CopiedHeader(ModelFile file) =>
        $"// Imported by uCodeFirst.Importer from ModelsBuilder output ({Path.GetFileName(file.Path)}).{file.NewLine}" +
        $"// No uSync content type behind it (media/member type), so it has no uCodeFirst attributes. Edit it by hand.{file.NewLine}";

    private static bool IsImported(ModelFile file, IReadOnlyDictionary<string, USyncContentType> contentTypesByAlias) =>
        file.Models.Any(m => contentTypesByAlias.ContainsKey(m.Alias));

    // Models/ is split by what a type is for; the namespace stays the same in every folder.
    private static string ModelFolder(ModelClass model, IReadOnlyDictionary<string, USyncContentType> contentTypesByAlias,
        ISet<string> composedAliases, IReadOnlyDictionary<string, string> compositionFaceByClass) =>
        composedAliases.Contains(model.Alias) || compositionFaceByClass.ContainsKey(model.Name) ? "Compositions"
        : contentTypesByAlias[model.Alias].IsElement ? "Elements"
        : "Pages";

    // A composition target's ModelsBuilder file holds both the model class and its "I" + class name mixin interface.
    private static Dictionary<string, string> CompositionFaces(IEnumerable<(ModelFile File, ModelClass Model)> models)
    {
        var faces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (file, model) in models)
        {
            var implemented = ModelFile.BaseTypeNames(model.Declaration).ToHashSet();
            var face = file.Interfaces.FirstOrDefault(i => i.Identifier.Text == "I" + model.Name && implemented.Contains(i.Identifier.Text));
            if (face is not null)
                faces[model.Name] = face.Identifier.Text;
        }

        return faces;
    }

    private static void Write(string path, string text, bool bom) =>
        File.WriteAllText(path, text, new UTF8Encoding(bom));
}
