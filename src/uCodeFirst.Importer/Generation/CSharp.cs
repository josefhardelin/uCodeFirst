using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace uCodeFirst.Importer.Generation;

internal static class CSharp
{
    public static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    public static string Literal(bool value) => value ? "true" : "false";

    /// <summary>The alias the scanner derives when an attribute sets none: the name with its first letter lowered.</summary>
    public static string DefaultAlias(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// "Image DAM Picker" → "ImageDAMPicker", "True/false" → "TrueFalse": letters and digits are kept as written,
    /// everything else separates words, and each word starts upper-case.
    /// </summary>
    public static string ToPascalIdentifier(string name)
    {
        var builder = new StringBuilder(name.Length);
        var startOfWord = true;
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c))
            {
                startOfWord = true;
                continue;
            }

            builder.Append(startOfWord ? char.ToUpperInvariant(c) : c);
            startOfWord = false;
        }

        if (builder.Length == 0 || char.IsDigit(builder[0]))
            builder.Insert(0, '_');

        return builder.ToString();
    }

    /// <summary>
    /// A C# raw string literal holding <paramref name="content"/>, laid out multi-line at
    /// <paramref name="indent"/>, with a delimiter long enough for any quote run inside it.
    /// </summary>
    public static string RawStringLiteral(string content, string indent, string newLine)
    {
        var longestQuoteRun = 0;
        var run = 0;
        foreach (var c in content)
        {
            run = c == '"' ? run + 1 : 0;
            longestQuoteRun = Math.Max(longestQuoteRun, run);
        }

        var delimiter = new string('"', Math.Max(3, longestQuoteRun + 1));
        var lines = content.Replace("\r\n", "\n").Split('\n');

        var builder = new StringBuilder();
        builder.Append(delimiter).Append(newLine);
        foreach (var line in lines)
            builder.Append(line.Length == 0 ? "" : indent).Append(line).Append(newLine);
        builder.Append(indent).Append(delimiter);
        return builder.ToString();
    }
}
