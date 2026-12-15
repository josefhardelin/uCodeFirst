using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Logging.Abstractions;
using uCodeFirst.Attributes;
using uCodeFirst.DataTypes;
using uCodeFirst.DataTypes.Bases;
using uCodeFirst.Discovery;
using uCodeFirst.Sync;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.Validation;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using DataType = Umbraco.Cms.Core.Models.DataType;

namespace uCodeFirst.Tests.Sync;

[TestFixture]
public class DataTypeSyncEngineTests
{
    [uCodeFirst.Attributes.DataType("Colours", Guid = "3fa85f64-5717-4562-b3fc-2c963f66afa6")]
    private sealed class ColoursDropdown : DropdownDataType
    {
        public override string[] Options { get; } = ["Red", "Blue"];
    }

    [DocumentType("Test Doc", Guid = "8f14e45f-ceea-467e-add2-1c9c56f1a17f")]
    private sealed class TestDoc
    {
        [ColoursDropdown]
        public string? Colour { get; set; }
    }

    private static IReadOnlyList<DocumentTypeDefinition> Scan() =>
        new DocumentTypeScanner().Scan(new[] { typeof(TestDoc).Assembly }).Where(d => d.ClrType == typeof(TestDoc)).ToList();

    private static Guid ColoursKey => Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6");

    [Test]
    public async Task EnsureDataTypesAsync_UpdatesExistingDataType_WhenConfigDiffers()
    {
        var editor = new FakeDataEditor("Umbraco.DropDown.Flexible");
        var serializer = new FakeJsonSerializer();

        // Stale config from a previous run — code now declares ["Red", "Blue"] via ColoursDropdown.
        var existing = new DataType(editor, serializer) { Key = ColoursKey, Name = "Colours" };
        existing.SetConfigurationData(new Dictionary<string, object> { ["multiple"] = false, ["items"] = new List<object> { "Red" } });

        var propertyEditors = new PropertyEditorCollection(new DataEditorCollection(() => [editor]));
        var service = new FakeDataTypeService(existing);
        var engine = new DataTypeSyncEngine(service, propertyEditors, serializer, NullLogger<DataTypeSyncEngine>.Instance);

        var result = await engine.EnsureDataTypesAsync(Scan());

        Assert.That(service.UpdateCallCount, Is.EqualTo(1));
        Assert.That(service.CreateCallCount, Is.EqualTo(0));
        Assert.That(result[ColoursKey], Is.SameAs(existing));
        Assert.That(existing.ConfigurationData["items"], Is.EqualTo(new List<object> { "Red", "Blue" }));
    }

    [Test]
    public async Task EnsureDataTypesAsync_DoesNotUpdate_WhenConfigUnchanged()
    {
        var editor = new FakeDataEditor("Umbraco.DropDown.Flexible");
        var serializer = new FakeJsonSerializer();

        // Deliberately different key order than BuildRecipe produces — JSON-equal but not
        // string-equal, mirroring what a DB round-trip does to dictionary ordering.
        var existing = new DataType(editor, serializer) { Key = ColoursKey, Name = "Colours", EditorUiAlias = "Umb.PropertyEditorUi.Dropdown" };
        existing.SetConfigurationData(new Dictionary<string, object>
        {
            ["items"] = new List<object> { "Red", "Blue" },
            ["multiple"] = false,
        });

        var propertyEditors = new PropertyEditorCollection(new DataEditorCollection(() => [editor]));
        var service = new FakeDataTypeService(existing);
        var engine = new DataTypeSyncEngine(service, propertyEditors, serializer, NullLogger<DataTypeSyncEngine>.Instance);

        await engine.EnsureDataTypesAsync(Scan());

        Assert.That(service.UpdateCallCount, Is.EqualTo(0));
        Assert.That(service.CreateCallCount, Is.EqualTo(0));
    }

    [uCodeFirst.Attributes.DataType("DAM Picker", Guid = "6a1c1a8e-0d4c-4f53-9e0b-0b0b5f1d6c11")]
    private sealed class DamPicker : PassThroughDataType
    {
        public override string EditorAlias => "Acme.DamPicker";
        public override string EditorUiAlias => "Acme.PropertyEditorUi.DamPicker";
        public override string? Configuration => """
            {
              "maxsize": 0,
              "multiple": false,
              "type": "Image",
              "crops": [ { "alias": "wide", "width": 1920, "ratio": 1.5 } ]
            }
            """;
    }

    private static PropertyDefinition DamProperty() =>
        new(Alias: "image", Name: "Image", GroupName: "Content", SortOrder: 0, Mandatory: false, Description: null, DataType: new DamPicker(), VariesByCulture: false);

    private static Guid DamKey => Guid.Parse("6a1c1a8e-0d4c-4f53-9e0b-0b0b5f1d6c11");

    [Test]
    public void PassThroughDataType_BuildRecipe_UsesEditorAliasesAndParsedConfiguration()
    {
        var recipe = new DamPicker().BuildRecipe(DamKey, "DAM Picker");

        Assert.Multiple(() =>
        {
            Assert.That(recipe.EditorAlias, Is.EqualTo("Acme.DamPicker"));
            Assert.That(recipe.EditorUiAlias, Is.EqualTo("Acme.PropertyEditorUi.DamPicker"));
            Assert.That(recipe.DatabaseType, Is.Null, "Storage type is left to the property editor.");
            Assert.That(recipe.ConfigData["type"], Is.EqualTo("Image"));
            Assert.That(recipe.ConfigData["multiple"], Is.EqualTo(false));
            Assert.That(recipe.ConfigData["maxsize"], Is.EqualTo(0L));
            var crop = (IDictionary<string, object?>)((IList<object?>)recipe.ConfigData["crops"])[0]!;
            Assert.That(crop["ratio"], Is.EqualTo(1.5m));
        });
    }

    [Test]
    public async Task PlanAsync_PassThroughDataType_SameConfigurationInDifferentKeyOrder_IsInSync()
    {
        var editor = new FakeDataEditor("Acme.DamPicker");
        var serializer = new FakeJsonSerializer();
        var existing = new DataType(editor, serializer) { Key = DamKey, Name = "DAM Picker", EditorUiAlias = "Acme.PropertyEditorUi.DamPicker" };
        existing.SetConfigurationData(serializer.Deserialize<Dictionary<string, object>>(
            """{ "type": "Image", "crops": [ { "ratio": 1.5, "width": 1920, "alias": "wide" } ], "multiple": false, "maxsize": 0 }""")!);

        var engine = new DataTypeSyncEngine(new FakeDataTypeService(existing), new PropertyEditorCollection(new DataEditorCollection(() => [editor])), serializer, NullLogger<DataTypeSyncEngine>.Instance);

        var plan = await engine.PlanAsync([DamProperty()]);

        Assert.That(plan.ToCreate, Is.Empty);
        Assert.That(plan.ToUpdate, Is.Empty, () => string.Join("; ", plan.ToUpdate.SelectMany(i => i.Changes ?? [])));
    }

    [Test]
    public async Task PlanAsync_ReportsMissingAndDifferingDataTypes_WithoutWriting()
    {
        var editor = new FakeDataEditor("Umbraco.DropDown.Flexible");
        var serializer = new FakeJsonSerializer();
        var existing = new DataType(editor, serializer) { Key = ColoursKey, Name = "Old Colours", EditorUiAlias = "Umb.PropertyEditorUi.Dropdown" };
        existing.SetConfigurationData(new Dictionary<string, object> { ["multiple"] = false, ["items"] = new List<object> { "Red", "Blue" } });

        var service = new FakeDataTypeService(existing);
        var engine = new DataTypeSyncEngine(service, new PropertyEditorCollection(new DataEditorCollection(() => [editor])), serializer, NullLogger<DataTypeSyncEngine>.Instance);

        var colours = Scan().Single(d => d.ClrType == typeof(TestDoc)).Properties.Single();
        var plan = await engine.PlanAsync([colours, DamProperty()]);

        Assert.Multiple(() =>
        {
            Assert.That(plan.ToCreate.Select(i => i.Alias), Is.EqualTo(new[] { "DAM Picker" }));
            Assert.That(plan.ToUpdate.Single().Changes, Is.EqualTo(new[] { "name 'Old Colours' → 'Colours'" }));
            Assert.That(service.CreateCallCount + service.UpdateCallCount, Is.Zero);
        });
    }

    [Test]
    public async Task EnsureDataTypesAsync_RenamesExistingDataType_WhenNameDiffers()
    {
        var editor = new FakeDataEditor("Umbraco.DropDown.Flexible");
        var serializer = new FakeJsonSerializer();
        var existing = new DataType(editor, serializer) { Key = ColoursKey, Name = "Old Colours", EditorUiAlias = "Umb.PropertyEditorUi.Dropdown" };
        existing.SetConfigurationData(new Dictionary<string, object> { ["multiple"] = false, ["items"] = new List<object> { "Red", "Blue" } });

        var service = new FakeDataTypeService(existing);
        var engine = new DataTypeSyncEngine(service, new PropertyEditorCollection(new DataEditorCollection(() => [editor])), serializer, NullLogger<DataTypeSyncEngine>.Instance);

        await engine.EnsureDataTypesAsync(Scan());

        Assert.That(service.UpdateCallCount, Is.EqualTo(1));
        Assert.That(existing.Name, Is.EqualTo("Colours"));
    }

    [uCodeFirst.Attributes.DataType("Alignment", Guid = "0d8b3c7e-6f41-4a2b-9c55-8e1f2a3b4c5d")]
    private sealed class AlignmentRadioList : PassThroughDataType
    {
        public override string EditorAlias => "Umbraco.RadioButtonList";
        public override string EditorUiAlias => "Umb.PropertyEditorUi.RadioButtonList";
        public override string? Configuration => """{ "items": [ "Left", "Right" ] }""";
    }

    private static PropertyDefinition AlignmentProperty() =>
        new(Alias: "alignment", Name: "Alignment", GroupName: "Content", SortOrder: 0, Mandatory: false, Description: null, DataType: new AlignmentRadioList(), VariesByCulture: false);

    // Regression: a pass-through value list's "items" used to parse as a List<object>, which Umbraco's own
    // validator rejects ("not a valid value list configuration"), so creating the data type failed on an empty DB.
    [Test]
    public void PassThroughDataType_StringArrayConfiguration_PassesUmbracoValueListValidation()
    {
        var items = new AlignmentRadioList().BuildRecipe(Guid.NewGuid(), "Alignment").ConfigData["items"];

        var errors = new ValueListUniqueValueValidator(new FakeJsonSerializer())
            .Validate(items, null, null, PropertyValidationContext.Empty());

        Assert.That(items, Is.InstanceOf<IEnumerable<string>>());
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void EnsureDataTypesAsync_CreateFails_StopsSyncListingEveryFailure()
    {
        var serializer = new FakeJsonSerializer();
        var editors = new PropertyEditorCollection(new DataEditorCollection(() =>
            [new FakeDataEditor("Umbraco.RadioButtonList"), new FakeDataEditor("Acme.DamPicker")]));
        var service = new FakeDataTypeService { CreateStatus = DataTypeOperationStatus.InvalidConfiguration };
        var engine = new DataTypeSyncEngine(service, editors, serializer, NullLogger<DataTypeSyncEngine>.Instance);

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.EnsureFromPropertiesAsync([AlignmentProperty(), DamProperty()], CancellationToken.None));

        Assert.That(ex!.Message, Does.Contain("2 data type(s) could not be created"));
        Assert.That(ex.Message, Does.Contain("'Alignment' (0d8b3c7e-6f41-4a2b-9c55-8e1f2a3b4c5d): InvalidConfiguration"));
        Assert.That(ex.Message, Does.Contain("'DAM Picker'"));
    }

    private sealed class FakeDataEditor(string alias) : IDataEditor
    {
        public string Alias { get; } = alias;
        public bool IsDeprecated => false;
        public IDictionary<string, object>? DefaultConfiguration => null;
        public IPropertyIndexValueFactory PropertyIndexValueFactory => throw new NotImplementedException();
        public IDataValueEditor GetValueEditor() => throw new NotImplementedException();
        public IDataValueEditor GetValueEditor(object? configurationObject) => throw new NotImplementedException();
        public IConfigurationEditor GetConfigurationEditor() => new FakeConfigurationEditor();
    }

    private sealed class FakeConfigurationEditor : IConfigurationEditor
    {
        public List<ConfigurationField> Fields { get; } = [];
        public IDictionary<string, object> DefaultConfiguration { get; } = new Dictionary<string, object>();
        public IDictionary<string, object> ToConfigurationEditor(IDictionary<string, object> configuration) => configuration;
        public IDictionary<string, object> FromConfigurationEditor(IDictionary<string, object> configuration) => configuration;
        public IDictionary<string, object> ToValueEditor(IDictionary<string, object> configuration) => configuration;
        public object ToConfigurationObject(IDictionary<string, object> configuration, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer) => configuration;
        public IDictionary<string, object> FromConfigurationObject(object configuration, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer) => (IDictionary<string, object>)configuration;
        public string ToDatabase(IDictionary<string, object> configuration, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer) => configurationEditorJsonSerializer.Serialize(configuration);
        public IDictionary<string, object> FromDatabase(string? configuration, IConfigurationEditorJsonSerializer configurationEditorJsonSerializer) => new Dictionary<string, object>();
        public IEnumerable<ValidationResult> Validate(IDictionary<string, object> configuration) => [];
    }

    private sealed class FakeJsonSerializer : IConfigurationEditorJsonSerializer
    {
        public string Serialize(object? input) => System.Text.Json.JsonSerializer.Serialize(input);
        public T? Deserialize<T>(string input) => System.Text.Json.JsonSerializer.Deserialize<T>(input);
        public bool TryDeserialize<T>(object input, out T? value) where T : class => throw new NotImplementedException();
    }

    // Minimal fake covering only what DataTypeSyncEngine calls (GetAsync/CreateAsync/UpdateAsync).
    // Other IDataTypeService members are unused by the engine and throw if ever exercised.
    private sealed class FakeDataTypeService(params IDataType[] existing) : IDataTypeService
    {
        private readonly Dictionary<Guid, IDataType> _byKey = existing.ToDictionary(d => d.Key);

        public int CreateCallCount { get; private set; }
        public int UpdateCallCount { get; private set; }
        public DataTypeOperationStatus CreateStatus { get; init; } = DataTypeOperationStatus.Success;

        public Task<IDataType?> GetAsync(Guid id) => Task.FromResult(_byKey.GetValueOrDefault(id));

        public Task<Attempt<IDataType, DataTypeOperationStatus>> CreateAsync(IDataType dataType, Guid userKey)
        {
            CreateCallCount++;
            if (CreateStatus != DataTypeOperationStatus.Success)
                return Task.FromResult(Attempt.FailWithStatus(CreateStatus, dataType));
            _byKey[dataType.Key] = dataType;
            return Task.FromResult(Attempt.SucceedWithStatus(DataTypeOperationStatus.Success, dataType));
        }

        public Task<Attempt<IDataType, DataTypeOperationStatus>> UpdateAsync(IDataType dataType, Guid userKey)
        {
            UpdateCallCount++;
            _byKey[dataType.Key] = dataType;
            return Task.FromResult(Attempt.SucceedWithStatus(DataTypeOperationStatus.Success, dataType));
        }

        public Task<IDataType?> GetAsync(string name) => throw new NotImplementedException();
        public Task<IEnumerable<IDataType>> GetAllAsync(params Guid[] keys) => throw new NotImplementedException();
        public Task<PagedModel<IDataType>> FilterAsync(string? name = null, string? editorUiAlias = null, string? editorAlias = null, int skip = 0, int take = 100) => throw new NotImplementedException();
        public IEnumerable<IDataType> GetAll(params int[] ids) => throw new NotImplementedException();
        public void Save(IDataType dataType, int userId = -1) => throw new NotImplementedException();
        public void Save(IEnumerable<IDataType> dataTypeDefinitions, int userId = -1) => throw new NotImplementedException();
        public void Delete(IDataType dataType, int userId = -1) => throw new NotImplementedException();
        public Task<Attempt<IDataType?, DataTypeOperationStatus>> DeleteAsync(Guid id, Guid userKey) => throw new NotImplementedException();
        public IEnumerable<IDataType> GetByEditorAlias(string propertyEditorAlias) => throw new NotImplementedException();
        public Task<IEnumerable<IDataType>> GetByEditorUiAlias(string editorUiAlias) => throw new NotImplementedException();
        public Attempt<OperationResult<MoveOperationStatusType>?> Move(IDataType toMove, int parentId) => throw new NotImplementedException();
        public Task<Attempt<IDataType, DataTypeOperationStatus>> MoveAsync(IDataType toMove, Guid? containerKey, Guid userKey) => throw new NotImplementedException();
        public Task<Attempt<IDataType, DataTypeOperationStatus>> CopyAsync(IDataType toCopy, Guid? containerKey, Guid userKey) => throw new NotImplementedException();
        public IEnumerable<ValidationResult> ValidateConfigurationData(IDataType dataType) => throw new NotImplementedException();

        [Obsolete] public Attempt<OperationResult<OperationResultType, EntityContainer>?> CreateContainer(int parentId, Guid key, string name, int userId = -1) => throw new NotImplementedException();
        [Obsolete] public Attempt<OperationResult?> SaveContainer(EntityContainer container, int userId = -1) => throw new NotImplementedException();
        [Obsolete] public EntityContainer? GetContainer(int containerId) => throw new NotImplementedException();
        [Obsolete] public EntityContainer? GetContainer(Guid containerId) => throw new NotImplementedException();
        [Obsolete] public IEnumerable<EntityContainer> GetContainers(string folderName, int level) => throw new NotImplementedException();
        [Obsolete] public IEnumerable<EntityContainer> GetContainers(IDataType dataType) => throw new NotImplementedException();
        [Obsolete] public IEnumerable<EntityContainer> GetContainers(int[] containerIds) => throw new NotImplementedException();
        [Obsolete] public Attempt<OperationResult?> DeleteContainer(int containerId, int userId = -1) => throw new NotImplementedException();
        [Obsolete] public Attempt<OperationResult<OperationResultType, EntityContainer>?> RenameContainer(int id, string name, int userId = -1) => throw new NotImplementedException();
        [Obsolete] public IDataType? GetDataType(string name) => throw new NotImplementedException();
        [Obsolete] public IDataType? GetDataType(int id) => throw new NotImplementedException();
    }
}
