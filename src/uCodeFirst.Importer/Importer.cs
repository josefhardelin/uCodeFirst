using System.Text;
using uCodeFirst.Importer.Generation;
using uCodeFirst.Importer.USync;

namespace uCodeFirst.Importer;

/// <param name="USyncFolder">The uSync export: the folder holding <c>ContentTypes/</c> and <c>DataTypes/</c> (or its parent, e.g. <c>uSync/</c> with a <c>v17/</c> inside).</param>
/// <param name="ModelsFolder">ModelsBuilder's output folder (<c>SourceCodeManual</c>/<c>SourceCodeAuto</c> mode), e.g. <c>umbraco/models</c>.</param>
/// <param name="OutputFolder">Where to write <c>Models/</c> and <c>DataTypes/</c>.</param>
/// <param name="DataTypesNamespace">Namespace for the generated data types; defaults to the models' namespace + ".DataTypes".</param>
/// <param name="Overwrite">Allow writing into an output folder that already has files in it.</param>
/// <param name="DictionaryNamespace">Namespace for the generated dictionary keys class; defaults to the models' namespace (usually already imported in views).</param>
internal sealed record ImportOptions(
    string USyncFolder,
    string ModelsFolder,
    string OutputFolder,
    string? DataTypesNamespace = null,
    bool Overwrite = false,
    string? DictionaryNamespace = null);

internal sealed record ImportResult(
    string OutputFolder,
    IReadOnlyList<USyncContentType> USyncContentTypes,
    IReadOnlyList<USyncDataType> USyncDataTypes,
    IReadOnlyList<USyncDictionaryItem> USyncDictionaryItems,
    int DocumentTypes,
    int ElementTypes,
    int Properties,
    IReadOnlyList<GeneratedDataType> DataTypes,
    IReadOnlyList<string> ModelFilesWritten,
    IReadOnlyList<string> CopiedVerbatim,
    IReadOnlyList<string> ContentTypesWithoutModel,
    IReadOnlyList<string> StaleFiles,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Converts a uSync + ModelsBuilder site to uCodeFirst models. The ModelsBuilder files are kept as they are —
/// same namespace, class names, return types and getters — with uCodeFirst attributes added from uSync; the data
/// types the content types use are generated alongside, keyed by their existing GUIDs. Media/member models (and any
/// other file with no uSync content type behind it) are copied verbatim. Dictionary items become one
/// <c>[DictionaryItem]</c> keys class (keys and hierarchy; translations stay in the backoffice).
/// </summary>
internal static class Importer
{
    public static ImportResult Run(ImportOptions options)
    {
        var uSyncFolder = ResolveUSyncFolder(options.USyncFolder);
        var contentTypes = USyncReader.ReadContentTypes(Path.Combine(uSyncFolder, "ContentTypes"));
        var dataTypes = USyncReader.ReadDataTypes(Path.Combine(uSyncFolder, "DataTypes"));
        var dictionaryItems = USyncReader.ReadDictionaryItems(Path.Combine(uSyncFolder, "Dictionary"));

        if (!Directory.Exists(options.ModelsFolder))
            throw new DirectoryNotFoundException($"Models folder not found: {options.ModelsFolder}");
        var modelFiles = Directory.EnumerateFiles(options.ModelsFolder, "*.cs", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal)
            .Select(ModelFile.Load)
            .ToList();

        var contentTypesByAlias = contentTypes.ToDictionary(c => c.Alias, StringComparer.OrdinalIgnoreCase);
        var models = modelFiles.SelectMany(f => f.Models.Select(m => (File: f, Model: m)))
            .Where(x => contentTypesByAlias.ContainsKey(x.Model.Alias))
            .ToList();

        var modelsNamespace = models.Select(x => x.File.Namespace).FirstOrDefault(n => n is not null) ?? "Umbraco.Cms.Web.Common.PublishedModels";
        var dataTypesNamespace = options.DataTypesNamespace ?? modelsNamespace + ".DataTypes";

        var usedDataTypeKeys = models
            .SelectMany(x => contentTypesByAlias[x.Model.Alias].Properties)
            .Select(p => p.DataTypeKey)
            .ToHashSet();
        var generatedDataTypes = new DataTypeGenerator(dataTypesNamespace, modelFiles.FirstOrDefault()?.NewLine ?? "\n")
            .Generate(dataTypes.Where(d => usedDataTypeKeys.Contains(d.Key)));

        var context = new ImportContext
        {
            ContentTypesByAlias = contentTypesByAlias,
            DataTypesByKey = generatedDataTypes.ToDictionary(d => d.Source.Key),
            ClassNameByAlias = models.ToDictionary(x => x.Model.Alias, x => x.Model.Name, StringComparer.OrdinalIgnoreCase),
            CompositionFaceByClass = CompositionFaces(models),
            ModelTypeNames = modelFiles.SelectMany(f => f.TypeNames).ToHashSet(StringComparer.Ordinal),
            DataTypesNamespace = dataTypesNamespace,
        };

        var output = Path.GetFullPath(options.OutputFolder);
        var modelsOutput = Path.Combine(output, "Models");
        var dataTypesOutput = Path.Combine(output, "DataTypes");
        var existingFiles = Directory.Exists(output)
            ? Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Select(Path.GetFullPath).ToHashSet()
            : [];
        if (existingFiles.Count > 0 && !options.Overwrite)
            throw new InvalidOperationException($"Output folder '{output}' isn't empty. Pass --overwrite to write into it anyway.");

        Directory.CreateDirectory(modelsOutput);
        Directory.CreateDirectory(dataTypesOutput);
        var written = new HashSet<string>();

        var rewriter = new ModelFileRewriter(context);
        var modelFilesWritten = new List<string>();
        var copied = new List<string>();
        foreach (var file in modelFiles)
        {
            var imported = file.Models.Any(m => contentTypesByAlias.ContainsKey(m.Alias));
            var target = Path.Combine(modelsOutput, imported ? file.OutputFileName : Path.GetFileName(file.Path));
            Write(target, imported ? rewriter.Rewrite(file) : file.Text, file.HasBom);
            written.Add(target);
            (imported ? modelFilesWritten : copied).Add(Path.GetFileName(target));
        }

        foreach (var dataType in generatedDataTypes)
        {
            var target = Path.Combine(dataTypesOutput, dataType.ClassName + ".cs");
            Write(target, dataType.Code, bom: false);
            written.Add(target);
        }

        var dictionaryCode = new DictionaryGenerator(options.DictionaryNamespace ?? modelsNamespace, newLine: modelFiles.FirstOrDefault()?.NewLine ?? "\n")
            .Generate(dictionaryItems, context.Warnings);
        if (dictionaryCode is not null)
        {
            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(output, "Dictionary")).FullName, "DictionaryKeys.cs");
            Write(target, dictionaryCode, bom: false);
            written.Add(target);
        }

        var importedTypes = models.Select(x => contentTypesByAlias[x.Model.Alias]).DistinctBy(c => c.Key).ToList();
        return new ImportResult(
            OutputFolder: output,
            USyncContentTypes: contentTypes,
            USyncDataTypes: dataTypes,
            USyncDictionaryItems: dictionaryItems,
            DocumentTypes: importedTypes.Count(c => !c.IsElement),
            ElementTypes: importedTypes.Count(c => c.IsElement),
            Properties: importedTypes.Sum(c => c.Properties.Count),
            DataTypes: generatedDataTypes,
            ModelFilesWritten: modelFilesWritten,
            CopiedVerbatim: copied,
            ContentTypesWithoutModel: contentTypes.Where(c => !context.ClassNameByAlias.ContainsKey(c.Alias)).Select(c => c.Alias).ToList(),
            StaleFiles: existingFiles.Where(f => !written.Contains(f)).Select(f => Path.GetRelativePath(output, f)).Order().ToList(),
            Warnings: context.Warnings);
    }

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

    private static string ResolveUSyncFolder(string folder)
    {
        if (Directory.Exists(Path.Combine(folder, "ContentTypes")))
            return folder;

        var versioned = Path.Combine(folder, "v17");
        if (Directory.Exists(Path.Combine(versioned, "ContentTypes")))
            return versioned;

        throw new DirectoryNotFoundException($"No ContentTypes folder under '{folder}' (or '{versioned}'). Point --usync at the uSync export, e.g. uSync/v17.");
    }

    private static void Write(string path, string text, bool bom) =>
        File.WriteAllText(path, text, new UTF8Encoding(bom));
}
