using Microsoft.Extensions.Options;
using uCodeFirst.DataTypes;
using uCodeFirst.Discovery;
using uCodeFirst.Sync;
using Umbraco.Cms.Core.Configuration.Models;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Strings;

namespace uCodeFirst.Tests.Sync;

[TestFixture]
public class ContentTypeLayoutTests
{
    private static readonly IShortStringHelper Helper = new DefaultShortStringHelper(Options.Create(new RequestHandlerSettings()));

    private static PropertyDefinition Property(string alias, string group, string? tab = null) =>
        new(Alias: alias, Name: alias, GroupName: group, SortOrder: 0, Mandatory: false, Description: null,
            DataType: new TextString(), VariesByCulture: false, TabName: tab);

    [TestCase("Content", "content")]
    [TestCase("Meta Tags", "metaTags")]
    [TestCase("SEO", "sEO")]
    [TestCase("hero", "hero")]
    [TestCase("Datacentre Roles", "datacentreRoles")]
    [TestCase("Call-to-action  2", "callToAction2")]
    public void DeriveAlias_MatchesBackofficeStyleAliases(string name, string expected) =>
        Assert.That(ContentTypeLayout.DeriveAlias(name), Is.EqualTo(expected));

    [Test]
    public void Resolve_TopLevelGroupsAreTabs_InFirstAppearanceOrder()
    {
        var layout = ContentTypeLayout.Resolve(
            [Property("a", "Content"), Property("b", "Settings"), Property("c", "Content")],
            declarations: null,
            existing: null);

        Assert.That(layout.Containers, Is.EqualTo(new[]
        {
            new ResolvedContainer("content", "Content", PropertyGroupType.Tab, 0),
            new ResolvedContainer("settings", "Settings", PropertyGroupType.Tab, 1),
        }));
    }

    [Test]
    public void Resolve_GroupWithTab_IsNestedGroupInsideThatTab()
    {
        var props = new[] { Property("title", "Meta Tags", tab: "SEO"), Property("noIndex", "Robots", tab: "SEO") };

        var layout = ContentTypeLayout.Resolve(props, declarations: null, existing: null);

        Assert.That(layout.Containers, Is.EqualTo(new[]
        {
            new ResolvedContainer("sEO", "SEO", PropertyGroupType.Tab, 0),
            new ResolvedContainer("sEO/metaTags", "Meta Tags", PropertyGroupType.Group, 0),
            new ResolvedContainer("sEO/robots", "Robots", PropertyGroupType.Group, 1),
        }));
        Assert.That(layout.ContainerFor(props[0]).Alias, Is.EqualTo("sEO/metaTags"));
    }

    [Test]
    public void Resolve_Declarations_OverrideAliasSortOrderAndContainerType()
    {
        var props = new[] { Property("a", "Content"), Property("b", "Meta Tags", tab: "SEO") };
        var declarations = new[]
        {
            new PropertyGroupDeclaration("Content", Tab: null, Alias: "mainContent", SortOrder: -1, IsGroup: true),
            new PropertyGroupDeclaration("SEO", Tab: null, Alias: null, SortOrder: 20, IsGroup: null),
            new PropertyGroupDeclaration("Meta Tags", Tab: "SEO", Alias: "sEO/meta", SortOrder: 5, IsGroup: null),
        };

        var layout = ContentTypeLayout.Resolve(props, declarations, existing: null);

        Assert.That(layout.Containers, Is.EquivalentTo(new[]
        {
            new ResolvedContainer("mainContent", "Content", PropertyGroupType.Group, -1),
            new ResolvedContainer("sEO", "SEO", PropertyGroupType.Tab, 20),
            new ResolvedContainer("sEO/meta", "Meta Tags", PropertyGroupType.Group, 5),
        }));
    }

    [Test]
    public void Resolve_WithoutDeclaredAlias_AdoptsExistingAliasByNameUnderTheSameParent()
    {
        var existing = new ContentType(Helper, parentId: -1);
        existing.PropertyGroups.Add(new PropertyGroup(true) { Alias = "seoTab", Name = "SEO", Type = PropertyGroupType.Tab });
        existing.PropertyGroups.Add(new PropertyGroup(true) { Alias = "seoTab/tags", Name = "Meta Tags", Type = PropertyGroupType.Group });
        existing.PropertyGroups.Add(new PropertyGroup(true) { Alias = "other/tags", Name = "Robots", Type = PropertyGroupType.Group });

        var layout = ContentTypeLayout.Resolve(
            [Property("title", "Meta Tags", tab: "SEO"), Property("noIndex", "Robots", tab: "SEO")],
            declarations: null,
            existing);

        Assert.That(layout.Containers.Select(c => c.Alias), Is.EqualTo(new[] { "seoTab", "seoTab/tags", "seoTab/robots" }),
            "'Robots' exists only under a different tab, so it isn't adopted.");
    }

    [Test]
    public void Resolve_ExistingContainerWithDerivedAlias_WinsOverOneMatchedByName()
    {
        var existing = new ContentType(Helper, parentId: -1);
        existing.PropertyGroups.Add(new PropertyGroup(true) { Alias = "legacy", Name = "Settings", Type = PropertyGroupType.Tab });
        existing.PropertyGroups.Add(new PropertyGroup(true) { Alias = "settings", Name = "Old name", Type = PropertyGroupType.Tab });

        var layout = ContentTypeLayout.Resolve([Property("a", "Settings")], declarations: null, existing);

        Assert.That(layout.Containers.Single().Alias, Is.EqualTo("settings"));
    }
}
