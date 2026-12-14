using uCodeFirst;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;

namespace Basicv17.Models.Compositions;

[CompositionType("SEO", Icon: ContentTypeIcon.Globe, Color: ContentTypeColor.Green, Folder: "Compositions", Guid = "c0000001-0000-0000-0000-000000000001")]
// Tabs/groups sort by first appearance unless declared; this keeps the SEO tab after the page's own tabs.
[PropertyGroup("SEO", SortOrder = 20)]
public interface ISeoComposition
{
    // Tab = "SEO" nests the "Meta Tags" group inside an "SEO" tab (aliases "sEO" and "sEO/metaTags").
    [Group("Meta Tags", SortOrder: 0, Tab = "SEO")]
    [TextString(Name = "Page Title", LabelOnTop = true)]
    string? PageTitle { get; }

    [Group("Meta Tags", SortOrder: 1, Tab = "SEO")]
    [TextArea(Name = "Meta Description", ValidationRegex = "^.{0,160}$", ValidationRegexMessage = "Keep the meta description under 160 characters.")]
    string? MetaDescription { get; }
}
