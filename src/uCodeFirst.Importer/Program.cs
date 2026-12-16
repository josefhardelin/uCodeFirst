using uCodeFirst.Importer;
using uCodeFirst.Importer.Verification;

const string usage = """
    uCodeFirst.Importer — convert a uSync (or Umbraco Deploy) + ModelsBuilder site to uCodeFirst models.

    Usage:
      dotnet ucodefirst --source <folder> --models <folder> --out <folder> [options]

    Required:
      --source <folder>    The schema export, detected by what it holds:
                             uSync: ContentTypes/ and DataTypes/, optionally Dictionary/ and Templates/ (e.g. MySite/uSync/v17)
                             Umbraco Deploy: *.uda files (e.g. MySite/umbraco/Deploy)
                           --usync <folder> still works as another name for it
      --models <folder>    ModelsBuilder output (e.g. MySite/umbraco/models)
      --out <folder>       Where to write Models/, DataTypes/ and Dictionary/

    Options:
      --namespace <ns>             Base namespace for everything written (e.g. MySite.CodeFirst): models in <ns>.Models,
                                   data types in <ns>.DataTypes, dictionary keys in <ns>.Dictionary
      --models-namespace <ns>      Namespace for the models (default: <ns>.Models, or ModelsBuilder's without --namespace)
      --datatypes-namespace <ns>   Namespace for generated data types
                                   (default: <ns>.DataTypes, or <models namespace>.DataTypes without --namespace)
      --dictionary-namespace <ns>  Namespace for the generated DictionaryKeys class
                                   (default: <ns>.Dictionary, or <models namespace> without --namespace)
      --overwrite                  Write into a non-empty --out folder (files are overwritten, never deleted)
      --verify                     Afterwards, compile the output, run uCodeFirst's scanner and pre-flight validation
                                   on it, and compare the result with the export (exit code 3 if anything differs)
    """;

string? source = null, models = null, output = null, dataTypesNamespace = null, dictionaryNamespace = null, baseNamespace = null, modelsNamespace = null;
var overwrite = false;
var verify = false;

for (var i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");

    switch (args[i])
    {
        case "--source" or "--usync": source = Next(); break;
        case "--models": models = Next(); break;
        case "--out": output = Next(); break;
        case "--namespace": baseNamespace = Next(); break;
        case "--models-namespace": modelsNamespace = Next(); break;
        case "--datatypes-namespace": dataTypesNamespace = Next(); break;
        case "--dictionary-namespace": dictionaryNamespace = Next(); break;
        case "--overwrite": overwrite = true; break;
        case "--verify": verify = true; break;
        case "-h" or "--help":
            Console.WriteLine(usage);
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument '{args[i]}'.{Environment.NewLine}{Environment.NewLine}{usage}");
            return 2;
    }
}

if (source is null || models is null || output is null)
{
    Console.Error.WriteLine(usage);
    return 2;
}

ImportResult result;
try
{
    result = Importer.Run(new ImportOptions(source, models, output, dataTypesNamespace, overwrite, dictionaryNamespace, baseNamespace, modelsNamespace));
}
catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Import failed: {ex.Message}");
    return 1;
}

Console.WriteLine($"Imported {result.DocumentTypes} document types and {result.ElementTypes} element types ({result.Properties} properties) into {Path.GetFullPath(output)}:");
Console.WriteLine($"  Models/     {result.ModelFilesWritten.Count} model files with attributes added (Pages/, Elements/, Compositions/), {result.OtherModels.Count} without attributes (Media/, Members/, other models)");
Console.WriteLine($"  DataTypes/  {result.DataTypes.Count} data types — {result.DataTypes.Count(d => d.TypedBase is not null)} on a typed base, {result.DataTypes.Count(d => d.TypedBase is null)} pass-through");
if (result.USyncTemplates.Count > 0)
    Console.WriteLine($"  Models/     Templates.cs — {result.USyncTemplates.Count} templates (aliases, masters and keys; views stay in Views/)");
if (result.USyncDictionaryItems.Count > 0)
    Console.WriteLine($"  Dictionary/ DictionaryKeys.cs — {result.USyncDictionaryItems.Count} dictionary items (keys and hierarchy; translations stay in the backoffice)");

var untypedBlocks = result.DataTypes.Where(d => d.Gaps.Count > 0).ToList();
if (untypedBlocks.Count > 0)
{
    Console.WriteLine($"{Environment.NewLine}Block List/Grid data types left pass-through ({untypedBlocks.Count}) — parts of their configuration the typed");
    Console.WriteLine("BlockListDataType/BlockGridDataType can't express yet. Report them so the typed base can cover them:");
    foreach (var dataType in untypedBlocks)
    {
        Console.WriteLine($"  {dataType.ClassName} ('{dataType.Source.Name}', {dataType.Source.EditorAlias}):");
        foreach (var gap in dataType.Gaps)
            Console.WriteLine($"    - {gap}");
    }
}

if (result.ContentTypesWithoutModel.Count > 0)
    Console.WriteLine($"{Environment.NewLine}Content types with no ModelsBuilder model (not imported): {string.Join(", ", result.ContentTypesWithoutModel)}");

if (result.StaleFiles.Count > 0)
{
    Console.WriteLine($"{Environment.NewLine}Files already in the output folder that this run didn't write (left in place — delete them if they're stale):");
    foreach (var file in result.StaleFiles)
        Console.WriteLine($"  {file}");
}

if (result.Warnings.Count > 0)
{
    Console.WriteLine($"{Environment.NewLine}{result.Warnings.Count} warning(s) — places where sync would not reproduce the export exactly:");
    foreach (var warning in result.Warnings)
        Console.WriteLine($"  - {warning}");
}

var exitCode = 0;
if (verify)
{
    var imported = result.USyncContentTypes.Where(c => !result.ContentTypesWithoutModel.Contains(c.Alias)).ToList();
    var verification = RoundTripVerifier.Verify(result.OutputFolder, imported, result.USyncDataTypes, result.USyncDictionaryItems, result.USyncTemplates);
    Console.WriteLine();
    Console.WriteLine($"Verification: compiled the output and scanned {verification.ContentTypes} content types, {verification.Properties} properties, {verification.DataTypes} data types, {verification.DictionaryItems} dictionary items and {verification.Templates} templates.");
    if (verification.Findings.Count == 0)
    {
        Console.WriteLine("  They pass pre-flight validation and match the export.");
    }
    else
    {
        Console.WriteLine($"  {verification.Findings.Count} difference(s) from the export:");
        foreach (var finding in verification.Findings)
            Console.WriteLine($"  - {finding}");
        exitCode = 3;
    }
}

Console.WriteLine($"""

    Next steps:
      1. Replace the site's ModelsBuilder output with Models/ (models and Templates.cs) and add DataTypes/ and Dictionary/ to the project.
         The models use nullable annotations (string?), so the site's .csproj needs <Nullable>enable</Nullable>.
         If the models' namespace changed, update the @using in Views/_ViewImports.cshtml (and any other code using it).
      2. Turn ModelsBuilder off (Umbraco:CMS:ModelsBuilder:ModelsMode = "Nothing").
      3. Set uCodeFirst:Enabled to false everywhere except development (see the README).
      4. Build, start against a copy of the database, and check the uCodeFirst dry-run plan is empty.
    """);

return exitCode;
