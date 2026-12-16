# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Sample project

`samples/Basicv17/` is a working Umbraco site that demonstrates the library API. **Always update it when a public API changes** — attribute signatures, namespace moves, new required patterns, etc. The sample should compile and reflect the current API at all times. It references the library via a local `ProjectReference`.

`samples/Basicv17/.claude/skills/ucodefirst/SKILL.md` is a consumer-facing agent skill (Claude Code discovers it automatically when the sample is opened as/under the working directory; `samples/Basicv17/AGENTS.md` points other agents at the same file). It documents attribute syntax by example — **when a public API changes, check this file too**, not just the sample's `.cs` files. See `README.md`'s "AI coding agent skill" section and `docs/research/nuget-agent-skills-delivery.md` for why it lives here instead of shipping in the NuGet package.

## Commands

```bash
# Build
dotnet build

# Run tests
dotnet test

# Run a single test (by name filter)
dotnet test --filter "FullyQualifiedName~TestClassName"

# Pack the library, and the importer as a .NET tool (both get UCodeFirstVersion from Directory.Build.props)
dotnet pack src/uCodeFirst/uCodeFirst.csproj
dotnet pack src/uCodeFirst.Importer/uCodeFirst.Importer.csproj
```

Target framework is `net10.0` across all projects (set in `Directory.Build.props`). Nullable and implicit usings are enabled solution-wide.

## Architecture

This is a library (`src/uCodeFirst`) that syncs C# class definitions into an Umbraco 17+ database on startup. `src/uCodeFirst.Importer` is a
console tool, packed as the `dotnet ucodefirst` .NET tool (`Our.Umbraco.CodeFirst.Importer`, same version as the library via `UCodeFirstVersion` in `Directory.Build.props`), that converts an existing uSync (or Umbraco Deploy `.uda`) + ModelsBuilder site into attributed models, data types
and dictionary keys; it reuses the library's internals (`ContentTypeLayout`, scanner, validator) via
`InternalsVisibleTo`, and its `--verify` compiles the output and compares it with uSync. The test project lives in `tests/uCodeFirst.Tests` (NUnit). A sample Umbraco site sits in `samples/Basicv17`.

### Startup flow

1. `CodeFirstComposer` (auto-discovered by Umbraco's `IComposer` mechanism) calls `builder.AddCodeFirst()`.
2. `AddCodeFirst()` registers all services and wires `CodeFirstStartupHandler` to `UmbracoApplicationStartedNotification`.
3. On startup, `CodeFirstStartupHandler` calls `CodeFirstSyncService.SyncAsync(assemblies)` — skips if the runtime level is not `Run` (DB not yet installed).

### Sync pipeline (`Sync/`)

`CodeFirstSyncService` orchestrates three sequential steps:

1. **Scan** — `DocumentTypeScanner` reflects over all loaded assemblies and builds `DocumentTypeDefinition` records from classes/interfaces decorated with `[DocumentType]`, `[ElementType]`, or `[CompositionType]`.
2. **Validate** — `PreFlightValidator` checks for duplicate aliases/GUIDs, duplicate property aliases, and dangling `[AllowedChildren]`/block-type/composition references. Throws a single aggregated error on any failure; sync never partially applies.
3. **Sync** — Two engines run in order:
   - `DataTypeSyncEngine`: ensures shared Umbraco data types exist (keyed by the `Guid` on each data-type class's `[DataType]` attribute).
   - `ContentTypeSyncEngine`: create/update content types in three passes — (1) create/update all types and folders, (2) wire `AllowedChildren`, (3) wire compositions.

### Attribute → editor mapping (`DataTypes/`)

Each property-editor attribute (`[TextString]`, `[RichText]`, `[Dropdown]`, ...) is a `DataTypeBase` subclass
carrying `[DataType(Name, Guid = ...)]`; its `BuildRecipe()` returns an `EditorRecipe` (editor alias, UI alias,
configuration, optional storage type). The abstract `*DataType` bases live in `uCodeFirst.DataTypes.Bases` and
the ready-made wrappers in `uCodeFirst.DataTypes`. Adding a built-in editor means adding a base + wrapper pair;
`PassThroughDataType` covers any other editor from raw configuration JSON.

Block List/Grid settings are the exception to hand-written dictionaries: each property of the block bases and their
records (`BlockDefinition`, `BlockGroup`, `BlockGridArea`, ...) carries an internal `[ConfigKey("jsonKey")]`, and
`BlockConfiguration` writes them generically (null = key left out). The importer's `BlockDataTypeGenerator` reads uSync
configuration back through the same attributes, so when it reports a gap (`blocks[3].hideContentEditor: no typed
setting for it`), closing it is one new `[ConfigKey]` property — plus a value case in the reader/writer only for a new
value shape.

### Compositions

Compositions are modelled as C# interfaces marked with `[CompositionType]` (which can itself vary by culture / be an element type). A document/element type class implements those interfaces to inherit the composition. The scanner excludes interface properties from the implementing class's own property list to avoid duplication.

Two more composition sources: a class inheriting directly from another `[DocumentType]`/`[ElementType]` class composes it, and an interface marked `[CompositionOf(typeof(X))]` is the "composition face" of class `X` (ModelsBuilder's `IPerson` + `Person` mixin shape) — implementing it composes `X`, except in `X` itself.

### Folders

Backoffice folder paths (e.g. `"Pages/Articles"`) are specified on `[DocumentType(Folder: "...")]`. Folder GUIDs are derived deterministically via MD5 from `consid.codefirst:folder:<path>` so they are stable across restarts; a segment that doesn't exist under that key is next looked up by name under the same parent, so existing backoffice/uSync folders are reused rather than duplicated.

### Backoffice dry-run dashboard

`CodeFirstSyncService.ComputePlanAsync` computes the same create/update/prune plan the startup log prints, but returns it as a serializable `CodeFirstPlanResult` instead of only logging it. `Api/PlanCodeFirstController` (`GET /umbraco/management/api/v1/code-first/plan`) exposes a live computation of that DTO, authenticated via the inherited `ManagementApiControllerBase` backoffice policies, and works regardless of the `Enabled` setting. A Lit web component (`src/uCodeFirst/wwwroot/App_Plugins/uCodeFirst/plan-dashboard.element.js` + `umbraco-package.json`) registers under the Settings section and renders the plan, with a manual "run dry-run now" button. Shipping these static backoffice assets required switching `uCodeFirst.csproj` to the `Microsoft.NET.Sdk.Razor` SDK (Static Web Assets packaging) and adding an `Umbraco.Cms.Api.Management` package reference.

## Verification

Do not run the sample site (`dotnet run` in `samples/Basicv17`) to verify changes. Verify by building
(`dotnet build`) and reading the code/generated behavior instead.

## Dev vs production

The sync should only run in development. `CodeFirstComposer` registers the package unconditionally, so an
`IsDevelopment()` guard around `AddCodeFirst()` in `Program.cs` has no effect — gating is configuration:
`uCodeFirst:Enabled` is `false` in the consuming site's `appsettings.json` and `true` only in
`appsettings.Development.json`. With `Enabled=false`, startup runs a dry run (`uCodeFirst:DryRunOnStartup`,
default `true`) that logs a warning when the database differs from the code.

In production, use uSync to import `.uSync` files generated from the dev environment.

### Plan/sync diff

`ContentTypeSyncEngine`/`MediaTypeSyncEngine`/`DataTypeSyncEngine` each diff a definition against the database
before writing: the plan (`PlanAsync`) lists only types that differ, with one human-readable string per
difference, and sync applies + saves only those. Tab/group layout, property placement and the property-level
diff/apply live in `Sync/ContentTypeLayout.cs`, shared by both type engines; folder lookup (deterministic key,
then existing folder by name) in `Sync/FolderResolver.cs`. When adding a synced setting, add it to both the
diff and the apply side — `ContentTypeSyncEngineTests.SyncAsync_ThenPlanAsync_FindsNothingLeftToChange` checks
that the two agree.
