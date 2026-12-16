# uCodeFirst

[![NuGet](https://img.shields.io/nuget/v/Our.Umbraco.CodeFirst.svg)](https://www.nuget.org/packages/Our.Umbraco.CodeFirst)

Code-first schema authoring for Umbraco 17+. Define document types as C# classes; the package syncs them into the Umbraco database on startup — no backoffice clicking, no generate step.

```csharp
[DocumentType("News Article", AllowedAtRoot: true, Guid = "8f3c1a2b-3e4d-4f5a-b6c7-d8e9f0a1b2c3")]
public partial class NewsArticle : PublishedContentModel
{
    private readonly IPublishedValueFallback _publishedValueFallback;

    public NewsArticle(IPublishedContent content, IPublishedValueFallback fallback)
        : base(content, fallback) => _publishedValueFallback = fallback;

    [Group(Groups.Content, SortOrder: 0)]
    [TextString(Name = "Headline", Mandatory = true)]
    public string? Headline => this.PropertyValue<string>(_publishedValueFallback);

    [Group(Groups.Content, SortOrder: 1)]
    [RichText(Name = "Body")]
    public IHtmlEncodedString? Body => this.PropertyValue<IHtmlEncodedString>(_publishedValueFallback);
}
```

---

## Installation

Requires Umbraco 17.4.2+ and .NET 10.

### 1. Add the package

```bash
dotnet add package Our.Umbraco.CodeFirst --prerelease
```

`--prerelease` is required while the package is in beta.

> **The NuGet id is `Our.Umbraco.CodeFirst`, but the namespace is `uCodeFirst`.**
> The shorter id was already taken on nuget.org by an unrelated package, so the
> published id follows the `Our.Umbraco.*` convention the Umbraco community uses
> for third-party packages. Nothing changes in your code — you still write
> `using uCodeFirst;`.

<details>
<summary>Or reference the project directly (contributing, or tracking <code>main</code>)</summary>

In your Umbraco site's `.csproj`:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/uCodeFirst/src/uCodeFirst/uCodeFirst.csproj" />
</ItemGroup>
```

Use a relative or absolute path depending on your repo layout. For example, if both repos sit side-by-side:

```xml
<ProjectReference Include="../../uCodeFirst/src/uCodeFirst/uCodeFirst.csproj" />
```

This is what `samples/Basicv17` does.

</details>

### 2. Disable ModelsBuilder

In `appsettings.json`, turn off ModelsBuilder — your classes are the models:

```json
{
  "Umbraco": {
    "CMS": {
      "ModelsBuilder": {
        "ModelsMode": "Nothing"
      }
    }
  }
}
```

### 3. Register the package

The package auto-registers via `CodeFirstComposer` (Umbraco's `IComposer` mechanism). Nothing extra required.
Whether it *syncs* is controlled by configuration, not registration — see [Dev vs production](#dev-vs-production).

If you prefer explicit registration (e.g. to control order), call it in `Program.cs`:

```csharp
builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddDeliveryApi()
    .AddCodeFirst()   // ← add this
    .Build();
```

### Versioning

The **major version tracks the Umbraco major** it targets — `17.x` → Umbraco 17 — following the
convention uSync and other Umbraco libraries use. Minor and patch are this package's own; `17.3.0`
would mean "3rd feature release for the Umbraco 17 line", not "built for Umbraco 17.3".

So pick the major matching your Umbraco version. The exact minimum (currently Umbraco 17.4.2) is
declared as a normal NuGet dependency range and resolved for you on install.

---

## Writing document types

### Minimal example

```csharp
using uCodeFirst.Attributes;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Strings;
using Umbraco.Cms.Web.Common.PublishedModels;
using Umbraco.Extensions;

[DocumentType(
    "News Article",
    Alias: "newsArticle",          // optional — defaults to camelCase class name
    Icon: "icon-newspaper",
    AllowedAtRoot: true,
    Guid = "8f3c1a2b-3e4d-4f5a-b6c7-d8e9f0a1b2c3")]
[PublishedModel("newsArticle")]
public partial class NewsArticle : PublishedContentModel
{
    private readonly IPublishedValueFallback _publishedValueFallback;

    public NewsArticle(IPublishedContent content, IPublishedValueFallback fallback)
        : base(content, fallback) => _publishedValueFallback = fallback;

    [Group(Groups.Content, SortOrder: 0)]
    [TextString(Name = "Headline", Mandatory = true)]
    public string? Headline => this.PropertyValue<string>(_publishedValueFallback);

    [Group(Groups.Content, SortOrder: 1)]
    [RichText(Name = "Body")]
    public IHtmlEncodedString? Body => this.PropertyValue<IHtmlEncodedString>(_publishedValueFallback);
}
```

### Reading property values

`this.PropertyValue<T>(_publishedValueFallback)` reads a property with the alias sync gives it: the property editor attribute's `Alias` if set, otherwise the property name with its first letter lowered (`Headline` → `headline`). It looks the alias up on the property, a base class, or the composition that declares it, so composing classes need no aliases either. The alias is written at most once: `[TextString(Alias = "SEOTitle")] public string? SeoTitle => this.PropertyValue<string>(_publishedValueFallback);`. It finds the property by the caller's name, so call it directly from the property's getter; elsewhere, use Umbraco's `Value<T>(fallback, "alias")`. It's in the `uCodeFirst` namespace, and takes the same optional `culture`, `segment`, `fallback` and `defaultValue` as `Value<T>`.

For another culture or segment outside the model (typically a view), use `startPage.PropertyValueFor(x => x.Heading, culture)` — not Umbraco's `ValueFor`, which finds the alias through ModelsBuilder's `[ImplementPropertyType]` and throws without it. The `UCF004` analyzer reports `ValueFor` on such a property as a build error (views included), with a code fix.

### GUIDs

Every document type — and every data type, dictionary item and template — needs a **stable, explicit GUID**, set via `Guid = "..."` (a settable property, not a constructor argument). Easiest: leave it unset — the `UCF001` Roslyn analyzer flags the missing GUID as a build error with a code fixer that generates one for you. Or generate one yourself with `uuidgen` (macOS/Linux), `New-Guid` (PowerShell), or any online tool. Never change it once set — it's the stable identity across environments and renames.

### Property editors

| Attribute | Umbraco editor | Notes |
|---|---|---|
| `[TextString]` | Text Box | `MaxLength` optional |
| `[TextArea]` | Text Area | `MaxLength` optional |
| `[RichText]` | Rich Text (Tiptap) | |
| `[Numeric]` | Integer | |
| `[TrueFalse]` | Toggle | |
| `[DatePicker]` | Date Picker | |
| `[Dropdown]` | Dropdown | `AllowMultiple`, `Options = new[]{"a","b"}` |

All share `Name`, `Alias`, `Mandatory`, `Description` parameters.

### `DataTypes` vs. `DataTypes.Bases`

`uCodeFirst.DataTypes` holds only the ready-to-use attributes above (`Tags`, `Numeric`, `Dropdown`,
...) — the namespace you `using` for everyday properties. The abstract class backing each one (e.g.
`TagsDataType`, `NumericDataType`, `DropdownDataType`) lives in a separate `uCodeFirst.DataTypes.Bases`
namespace instead.

You only need the second namespace when subclassing a base to customize its config knobs, since
`DataTypeBase` properties are get-only:

```csharp
using uCodeFirst.DataTypes.Bases;

[DataType("Priority Slider", Guid = "...")]
public sealed class PrioritySlider : SliderDataType
{
    public override int MinValue { get; } = 1;
    public override int MaxValue { get; } = 5;
}
```

This split exists to avoid a name collision: many display names for real Umbraco editors ("Tags",
"Dropdown", "Numeric", "Content Picker"...) are also, understandably, natural names for the
`XyzDataType` base classes a consumer would subclass. If a consumer's own `Consumer.DataTypes`
namespace ever declared a type with the same simple name as one of these bases (e.g. its own
`TagsDataType`), C# would silently bind every other `: TagsDataType` in that namespace to the
consumer's own type instead of the library's — even in unrelated files — producing confusing
`CS0509`/`CS0115` errors far from the real cause. Moving the bases to `DataTypes.Bases` makes that
collision far less likely, since it no longer shares a namespace with the real-editor-name
convention consumers use for their own types. The `UCF003` analyzer (below) catches what this
doesn't.

### Tabs and groups

Use the `Groups` constants class or any string:

```csharp
[Group(Groups.Content, SortOrder: 0)]    // "Content" tab
[Group(Groups.Settings, SortOrder: 0)]   // "Settings" tab
[Group("Custom Tab", SortOrder: 0)]      // arbitrary tab name
[Group("Meta Tags", SortOrder: 0, Tab = "SEO")]  // group "Meta Tags" nested in tab "SEO"
[Group(Groups.None, SortOrder: 0)]       // in no tab or group at all
```

Available constants: `Groups.Content`, `Groups.Settings`, `Groups.SEO`, `Groups.Navigation`, `Groups.Media`.

`SortOrder` on `[Group]` orders the *property*. The tabs/groups themselves sort in the order their first
property is declared, get an alias derived from their name (`"Meta Tags"` → `"metaTags"`, nested
`"sEO/metaTags"`), and are Tabs when top-level. An existing tab/group with the same name keeps the alias it
already has. To override any of that, declare `[PropertyGroup]` on the class/interface:

```csharp
[PropertyGroup("Hero", SortOrder = 20)]
[PropertyGroup("Meta Tags", Tab = "SEO", Alias = "sEO/metaTags")]
[PropertyGroup("Content", IsGroup = true)]   // top-level Group instead of a Tab
```

### Property settings

Every property-editor attribute also takes the backoffice's per-property settings:

```csharp
[TextString(
    Mandatory = true, MandatoryMessage = "Add a title",
    ValidationRegex = "^https?://", ValidationRegexMessage = "Must be a URL",
    LabelOnTop = true, VariesByCulture = true)]
```

`Guid = "..."` is optional on a property: when set, sync creates the property with that key and corrects an
existing property's key to match (as uSync does), so property keys line up with uSync across environments.
The importer fills it in from uSync. Left unset, Umbraco picks the key and sync never touches it.

### Compositions

A `[CompositionType]` interface is a composition; classes implementing it compose it:

```csharp
[CompositionType("SEO", VariesByCulture: true, Guid = "...")]
public interface ISeo
{
    [TextString(VariesByCulture = true)]
    string? MetaTitle { get; }
}
```

Set `VariesByCulture: true` on the composition for any of its properties to vary by culture, and
`IsElement: true` to keep it an element type (common on sites built in the backoffice).

A type that is used as a composition *and* on its own (a page, or a block) is a normal
`[DocumentType]`/`[ElementType]` class; give it a composition interface with `[CompositionOf]` — the shape
ModelsBuilder generates for mixins:

```csharp
[CompositionOf(typeof(Person))]
public interface IPerson { string? JobTitle { get; } }

[DocumentType("Person", Guid = "...")]
public partial class Person : PublishedContentModel, IPerson { [TextString] public string? JobTitle => ...; }

[DocumentType("Author", Guid = "...")]
public partial class Author : PublishedContentModel, IPerson { public string? JobTitle => ...; }  // composes Person
```

(A class can also compose exactly one other `[DocumentType]`/`[ElementType]` class by inheriting from it, e.g.
`class Author : Person`.)

### Block List and Block Grid

Subclass `BlockListDataType`/`BlockGridDataType` per property and point each block at its element type with
`typeof(...)` — pre-flight validation checks every element type a block, settings model or area allowance references:

```csharp
[DataType("Content Grid", Guid = "...")]
public sealed class ContentGrid : BlockGridDataType
{
    private static readonly BlockGroup Layout = new() { Name = "Layout", Key = "..." };

    public override BlockGroup[]? BlockGroups => [Layout];

    public override BlockDefinition[] Blocks =>
    [
        new() { ContentType = typeof(TextBlock), Group = Layout, Label = "{umbValue: heading}", ColumnSpanOptions = [6, 12] },
        new()
        {
            ContentType = typeof(TwoColumnBlock),
            Group = Layout,
            Areas = [new() { Key = "...", Alias = "left", ColumnSpan = 6, SpecifiedAllowance = [new() { ContentType = typeof(TextBlock) }] }]
        }
    ];

    public override BlockAmount? Amount => new() { Min = 1 };
}
```

A setting left null isn't written, so Umbraco's default applies; set it — even to its default — and it is written.
That is how a configuration the backoffice stored with explicit defaults (`"rowMinSpan": 1`) is reproduced exactly.
The grid's `AllowAtRoot` (true), `AllowInAreas` (false) and `Areas` (empty) are written unless set to null, because
the grid treats a missing `allowAtRoot` as false.

### Package and custom property editors

For editors uCodeFirst has no typed base for — package editors, your own — subclass `PassThroughDataType`
and give it the editor aliases and configuration JSON as-is. The JSON is compared semantically, so it can be
pasted straight from a uSync data type's `<Config>`:

```csharp
using uCodeFirst.DataTypes.Bases;

[DataType("Image DAM Picker", Guid = "b12da38e-0ff2-45f4-8ac0-99a584f326b7")]
public sealed class ImageDamPicker : PassThroughDataType
{
    public override string EditorAlias => "Acme.PropertyEditorSchema.DamPicker";
    public override string EditorUiAlias => "Acme.PropertyEditorUi.DamPicker";
    public override string? Configuration => """{ "multiple": false, "type": "Image" }""";
}

[ImageDamPicker] public IPublishedContent? Image => ...;
```

### Allowed children and root

```csharp
[DocumentType("Site Root", AllowedAtRoot: true, Guid = "...")]
[AllowedChildren(typeof(NewsArticle), typeof(LandingPage))]
public partial class SiteRoot : PublishedContentModel { ... }
```

Child types must also have `[DocumentType]` attributes. The package validates this at startup.

### Alias derivation

If you omit `Alias` on `[DocumentType]` or `[TextString]` etc., the alias is derived by lowercasing the first letter of the class/property name:
- `NewsArticle` → `newsArticle`
- `Headline` → `headline`

---

## Pre-flight validation

Before touching the database, the package runs a validation pass and **aborts with a single aggregated error** if any of the following are found:

- Duplicate document type alias or GUID across classes
- Duplicate property alias within a single class
- `[AllowedChildren]` referencing a type without `[DocumentType]`

Fix all reported errors and restart. The sync never partially applies.

---

## Dev vs production

| Environment | `uCodeFirst:Enabled` | At startup | Schema promotion |
|---|---|---|---|
| **Development** | `true` | Syncs code → DB | n/a |
| **Everything else** | `false` | Dry run: logs what sync *would* change | Import the uSync files exported from dev |

The package registers itself through `CodeFirstComposer`, so wrapping `AddCodeFirst()` in
`if (builder.Environment.IsDevelopment())` does **not** turn it off — the composer registers it anyway. Gate it
with configuration. `Enabled` defaults to `true`, so set it to `false` explicitly in the base file:

```jsonc
// appsettings.json
{ "uCodeFirst": { "Enabled": false } }

// appsettings.Development.json
{ "uCodeFirst": { "Enabled": true } }
```

| Setting | Default | |
|---|---|---|
| `uCodeFirst:Enabled` | `true` | Sync the C# schema into the database on startup. |
| `uCodeFirst:DryRunOnStartup` | `true` | Only when `Enabled` is `false`: compute the plan at startup and log it — as a **warning** when the database differs from the code (e.g. a deployment whose uSync import didn't run), as information when it matches. `false` skips all startup work. |
| `uCodeFirst:Strategy` | `NonDestructive` | `Destructive` also removes properties (and groups left empty) that are no longer declared in code. |
| `uCodeFirst:DetailedTimings` | `false` | After the startup sync or dry run, log a timing breakdown: count/total/avg/max per operation (scanning, every database get/create/update, diffs, folder lookups, each pass), plus the 25 slowest individual operations. For profiling slow startups. |

This keeps production schema changes deliberate and uSync-controlled.

### The dry-run plan

The plan diffs every code-first content type, media type, data type and dictionary item against the database. A type is only
listed when something actually differs, with each difference spelled out
(`property 'heroTitle': name 'Title' → 'Heading'`), so an **empty plan means sync would write nothing**. Sync
uses the same diff and skips saving unchanged types — an unchanged schema causes no writes, and on a site that
also runs uSync, no re-exports. Dictionary items are listed when they'd be created, renamed (same `Guid`, new
key text — translations kept) or moved to another parent. Languages, templates and content seeds aren't part of
the plan yet.

The same plan is available in the backoffice under **Settings → uCodeFirst**, computed live on demand.

## Adopting an existing site (uSync or Umbraco Deploy + ModelsBuilder)

The importer converts a site whose schema lives in uSync or Umbraco Deploy and whose models come from
ModelsBuilder (`SourceCodeManual`/`SourceCodeAuto`). It's a re-runnable .NET tool,
[`Our.Umbraco.CodeFirst.Importer`](https://www.nuget.org/packages/Our.Umbraco.CodeFirst.Importer), run as
`dotnet ucodefirst`. Use the same version as the `Our.Umbraco.CodeFirst` package the site references:

```bash
dotnet new tool-manifest   # once per repo, if there's no .config/dotnet-tools.json yet
dotnet tool install Our.Umbraco.CodeFirst.Importer --prerelease
dotnet ucodefirst --source MySite/uSync/v17 --models MySite/umbraco/models --out ./import --verify
```

To run it once without installing: `dnx Our.Umbraco.CodeFirst.Importer --prerelease -- --source ...`. From a clone
of this repo: `dotnet run --project src/uCodeFirst.Importer -- --source ...`.

`--source` is detected by what it holds: a uSync export (`ContentTypes/` in it or in `v17/`), or an Umbraco Deploy
export (`*.uda` files in it, `Revision/`, `Deploy/Revision/` or `umbraco/Deploy/Revision/` — so the site folder
works too). `--usync` is kept as another name for it. Deploy references other items by UDI and keeps folders as
separate container artifacts; the importer resolves both, so the output is the same as from the equivalent uSync
export. An export from an older Deploy version (e.g. 13) is read as it is, with a warning: its data types keep their
old editors and configuration, and list views (`IsContainer`) aren't carried over. Below, "uSync" stands for either.

| Output | What it is |
|---|---|
| `Models/` | Each ModelsBuilder file for a document/element type, sorted into `Pages/`, `Elements/` and `Compositions/` (anything another type composes) — same class names and getters, and `.generated.cs` dropped from the file names — with uCodeFirst attributes added from uSync: `[DocumentType]`/`[ElementType]` (same GUIDs), `[AllowedChildren]`, `[PropertyGroup]` where the tab/group layout needs it, `[CompositionOf]` on mixin interfaces, and `[Group]` + a data type attribute on each own property (its `Guid` the property's uSync key). ModelsBuilder's tooling output is dropped: the `<auto-generated>` header, `[GeneratedCode]`, doc comments repeating names/descriptions (the attributes carry them), and the `ModelItemType`/`GetModelContentType`/`GetModelPropertyType` helpers (`ModelTypeAlias` stays), as are `partial` on the classes and `virtual` on the properties (add them back where the site extends or mocks a model). Getters read with `PropertyValue<T>` instead of an alias string, so `[ImplementPropertyType]` (only ModelsBuilder reads it) goes, and ModelsBuilder's static mixin getters (`Hero.GetHeroButton(this, ...)`) are inlined and removed; an alias only stays spelled out where it isn't the camel-cased property name and nothing in code says so (a composed property of a type without attributes). Media/member models keep their getters as they were. `global::Namespace.Type` names become a `using Namespace;` plus the short name, wherever that binds to the same type and the using changes no other name in the file; where it wouldn't (a model called `Link` shadows `Umbraco.Cms.Core.Models.Link`), only `global::` is dropped. `[MaybeNull] string` becomes `string?`, so the site needs `<Nullable>enable</Nullable>`. Media/member models get the same cleanup, without attributes, in `Media/`/`Members/`. `Templates.cs` declares every uSync template as a `[Template]` const (value its alias, `Master =` its uSync parent, `Guid` its uSync key), and each type's `DefaultTemplate` references it (`Templates.Home`); view content stays in `Views/`. |
| `DataTypes/` | One `[DataType]` class per data type the properties use, keyed by its existing GUID: a typed base (`TextStringDataType`, ...) when uCodeFirst's defaults reproduce the uSync configuration exactly; a `BlockListDataType`/`BlockGridDataType` subclass (blocks as `typeof(Model)`, groups as fields) when the typed block base can write the configuration back exactly; otherwise `PassThroughDataType` with the configuration JSON verbatim. A Block List/Grid left pass-through lists, in its file and in the importer's output, each part of its configuration the typed base can't express yet (`blocks[3].hideContentEditor: no typed setting for it`). |
| `Dictionary/` | `DictionaryKeys.cs`: every dictionary item as a `[DictionaryItem]` const (parents as nested classes), each const's value being the real key and each `Guid` its uSync key. Translations stay in the backoffice. |

`--namespace <ns>` sets the base namespace for everything written: models go in `<ns>.Models` (one namespace for
all the model folders), data types in `<ns>.DataTypes` and dictionary keys in `<ns>.Dictionary` — e.g.
`--namespace MySite.CodeFirst` with `--out MySite/CodeFirst`. `--models-namespace`, `--datatypes-namespace` and
`--dictionary-namespace` override each one. Moving the models also rewrites ModelsBuilder's fully qualified
`global::Umbraco.Cms.Web.Common.PublishedModels.X` references; code outside the output that uses the old namespace
(`Views/_ViewImports.cshtml`, views with their own `@using`, controllers) needs updating. Without `--namespace`, the
models keep ModelsBuilder's namespace, data types go in `<models namespace>.DataTypes` and dictionary keys in the
models' namespace.

`--verify` compiles the output (reporting nullable warnings too), runs uCodeFirst's scanner and pre-flight validation
over it and compares the result with uSync — content type settings, properties, tab/group layout, data type configuration, template keys and masters, dictionary
hierarchy and keys — and exits with code 3 on any difference. The importer also lists, as warnings, anything uSync has
that uCodeFirst can't express (other list views, several allowed templates, segment variations, ...).

Then: replace the ModelsBuilder output with `Models/`, add `DataTypes/` and `Dictionary/`, set
`ModelsBuilder:ModelsMode` to `Nothing`, gate sync with `uCodeFirst:Enabled` (see above), and check that the dry-run
plan is empty against a copy of the real database before merging.

## AI coding agent skill

`samples/Basicv17/.claude/skills/ucodefirst/` ships a [Claude Code skill](https://code.claude.com/docs/en/skills)
that bridges familiar Umbraco backoffice concepts to uCodeFirst's C# attribute API and walks an agent
through scaffolding a new document/element type end-to-end (class, properties, template, view) — assuming
Umbraco fluency already, teaching only the code-first delta. `samples/Basicv17/AGENTS.md` points other
agents (Cursor, Copilot, etc.) at the same file.

Copy `.claude/skills/ucodefirst/` (and `AGENTS.md`, if useful) into your own project to get the same
guidance there. There's no automatic delivery via the NuGet package — see
`docs/research/nuget-agent-skills-delivery.md` for why (no package manager, for any AI coding tool,
auto-populates agent config today; every real mechanism needs an explicit action in the consuming repo).

---

## Roadmap

- [x] Element types, Block List, Block Grid
- [x] Compositions (C# interfaces → Umbraco compositions)
- [x] Template linkage
- [x] Code-first data type classes (`DataTypeBase` hierarchy, `[DataType]` attribute)
- [x] Roslyn analyzer (UCF001 — build error on missing GUID, with code fixer)
- [x] Roslyn analyzer (UCF003 — warns when a consumer type shadows a `uCodeFirst.*` base/wrapper type name)
- [x] Roslyn analyzer (UCF004 — build error on Umbraco's `ValueFor` against a property without `[ImplementPropertyType]`, with a code fix to `PropertyValueFor`)
- [x] Media types
- [x] Dictionary items (keys/hierarchy only — code owns structure, translations are backoffice/uSync-owned)
- [x] Languages
- [x] Backoffice dry-run dashboard (Settings-section Lit dashboard showing the live create/update/prune plan, with a manual "run dry-run now" trigger)
- [x] Diff-based plan: only types that differ are listed (with each difference), unchanged types are never re-saved; data types included
- [x] Nested groups (`[Group(Tab = ...)]`), `[PropertyGroup]` overrides, per-property validation settings
- [x] Culture-variant/element compositions, `[CompositionOf]` composition faces
- [x] `PassThroughDataType` for package and custom property editors
- [x] Importer for existing uSync + ModelsBuilder sites, with offline round-trip verification
- [ ] Dictionary item coverage dashboard (backoffice screen showing code-grounded vs. backoffice-only keys, translation status per culture)
- [ ] member types
- [ ] Property type validation — UCF002 analyzer + `PreFlightValidator` check that the C# property return type matches the data type (e.g. `[TrueFalse]` must be on a `bool?`)
- [ ] Source generator (removes explicit getter boilerplate)
- [ ] NuGet package release
