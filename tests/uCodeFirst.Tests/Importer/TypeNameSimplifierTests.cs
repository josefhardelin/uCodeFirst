using uCodeFirst.Importer.Generation;

namespace uCodeFirst.Tests.Importer;

[TestFixture]
public class TypeNameSimplifierTests
{
    [Test]
    public void Simplify_DropsQualifierOnlyWhereTheShortNameBindsToTheSameType()
    {
        var model = """
            using System;
            using Umbraco.Cms.Core.Models;
            using Umbraco.Cms.Core.Models.PublishedContent;

            namespace Site.Models
            {
                public class Page
                {
                    public global::Umbraco.Cms.Core.Models.PublishedContent.IPublishedContent? Picked => null;
                    public global::System.Collections.Generic.IEnumerable<global::Umbraco.Cms.Core.Models.PublishedContent.IPublishedContent>? Many => null;
                    public global::System.DateTime Date => default;
                    public global::Umbraco.Cms.Core.Models.Link? Umbraco => null;
                    public global::Site.Models.Link? Own => global::Site.Models.Link.Create();
                }
            }
            """;
        var link = "namespace Site.Models { public class Link { public static Link? Create() => null; } }";

        var simplified = TypeNameSimplifier.Simplify([model], [link]).Single();

        Assert.Multiple(() =>
        {
            Assert.That(simplified, Does.Contain("public IPublishedContent? Picked"));
            Assert.That(simplified, Does.Contain("public global::System.Collections.Generic.IEnumerable<IPublishedContent>? Many"), "No using for System.Collections.Generic.");
            Assert.That(simplified, Does.Contain("public DateTime Date"));
            Assert.That(simplified, Does.Contain("public global::Umbraco.Cms.Core.Models.Link? Umbraco"), "The model Link would shadow it.");
            Assert.That(simplified, Does.Contain("public Link? Own => Link.Create();"));
        });
    }
}
