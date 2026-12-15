using uCodeFirst.Importer.Generation;

namespace uCodeFirst.Tests.Importer;

[TestFixture]
public class TypeNameSimplifierTests
{
    private const string Link = "namespace Site.Models { public class Link { public static Link? Create() => null; } }";

    [Test]
    public void Simplify_AddsUsingsAndShortensNames()
    {
        var model = """
            using System;
            using Umbraco.Cms.Core.Models.PublishedContent;

            namespace Site.Models
            {
                public class Page
                {
                    public global::Umbraco.Cms.Core.Models.PublishedContent.IPublishedContent? Picked => null;
                    public global::System.Collections.Generic.IEnumerable<global::Umbraco.Cms.Core.Models.PublishedContent.IPublishedContent>? Many => null;
                    public global::Umbraco.Cms.Core.Models.Blocks.BlockListModel? Blocks => null;
                    public global::System.DateTime Date => default;
                    public global::Site.Models.Link? Own => global::Site.Models.Link.Create();
                }
            }
            """;

        var simplified = TypeNameSimplifier.Simplify([model], [Link]).Single();

        Assert.Multiple(() =>
        {
            Assert.That(simplified, Does.StartWith("using System;\nusing Umbraco.Cms.Core.Models.PublishedContent;\nusing System.Collections.Generic;\nusing Umbraco.Cms.Core.Models.Blocks;\n\nnamespace"));
            Assert.That(simplified, Does.Contain("public IPublishedContent? Picked"));
            Assert.That(simplified, Does.Contain("public IEnumerable<IPublishedContent>? Many"));
            Assert.That(simplified, Does.Contain("public BlockListModel? Blocks"));
            Assert.That(simplified, Does.Contain("public DateTime Date"));
            Assert.That(simplified, Does.Contain("public Link? Own => Link.Create();"));
            Assert.That(simplified, Does.Not.Contain("global::"));
        });
    }

    [Test]
    public void Simplify_KeepsTheNamespaceWhereTheShortNameWouldBindElsewhere()
    {
        var model = """
            using System;

            namespace Site.Models
            {
                public class Page
                {
                    public DateTime Date => default;
                    public global::Umbraco.Cms.Core.Models.Link? Button => null;
                    public global::Other.Thing? Thing => null;
                }
            }
            """;
        // "using Other;" would make DateTime ambiguous; "using Umbraco.Cms.Core.Models;" loses to the model Link.
        var other = "namespace Other { public class DateTime { } public class Thing { } }";

        var simplified = TypeNameSimplifier.Simplify([model], [Link, other]).Single();

        Assert.Multiple(() =>
        {
            Assert.That(simplified, Does.StartWith("using System;\n\nnamespace"), "No using that isn't needed or would change a binding.");
            Assert.That(simplified, Does.Contain("public DateTime Date"));
            Assert.That(simplified, Does.Contain("public Umbraco.Cms.Core.Models.Link? Button"));
            Assert.That(simplified, Does.Contain("public Other.Thing? Thing"));
        });
    }
}
