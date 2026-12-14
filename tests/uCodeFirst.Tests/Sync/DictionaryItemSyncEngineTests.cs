using Microsoft.Extensions.Logging.Abstractions;
using uCodeFirst.Discovery;
using uCodeFirst.Sync;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;

namespace uCodeFirst.Tests.Sync;

[TestFixture]
public class DictionaryItemSyncEngineTests
{
    private static readonly Guid ButtonsKey = Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly Guid SubmitKey = Guid.Parse("40000000-0000-0000-0000-000000000002");
    private static readonly Guid CancelKey = Guid.Parse("40000000-0000-0000-0000-000000000003");

    private static class Fixture
    {
        public const string Submit = nameof(Submit);
        public const string Cancel = nameof(Cancel);
    }

    private static DictionaryItemDefinition Submit() => new(
        typeof(Fixture).GetField(nameof(Fixture.Submit))!,
        "Submit",
        SubmitKey,
        [new DictionaryParentDefinition("Buttons", ButtonsKey)]);

    private static DictionaryItemDefinition Cancel() => new(
        typeof(Fixture).GetField(nameof(Fixture.Cancel))!,
        "Cancel",
        CancelKey,
        [new DictionaryParentDefinition("Buttons", ButtonsKey)]);

    private static DictionaryItemSyncEngine Engine(FakeDictionaryItemService service) =>
        new(service, NullLogger<DictionaryItemSyncEngine>.Instance);

    [Test]
    public async Task SyncAsync_MissingItems_AreCreatedWithTheirDeclaredKeys()
    {
        var service = new FakeDictionaryItemService();

        await Engine(service).SyncAsync([Submit()]);

        Assert.That(service.Created.Select(i => (i.ItemKey, i.Key, i.ParentId)), Is.EqualTo(new (string, Guid, Guid?)[]
        {
            ("Buttons", ButtonsKey, null),
            ("Submit", SubmitKey, ButtonsKey),
        }));
    }

    [Test]
    public async Task SyncAsync_ItemFoundByKey_IsLeftAlone()
    {
        var service = new FakeDictionaryItemService(
            new DictionaryItem("Buttons") { Key = ButtonsKey },
            new DictionaryItem(ButtonsKey, "Submit") { Key = SubmitKey });

        await Engine(service).SyncAsync([Submit()]);

        Assert.Multiple(() =>
        {
            Assert.That(service.Created, Is.Empty);
            Assert.That(service.Updated, Is.Empty);
        });
    }

    [Test]
    public async Task SyncAsync_ItemFoundByKeyWithOtherItemKey_IsRenamedInPlace()
    {
        var submit = new DictionaryItem(ButtonsKey, "Submit it") { Key = SubmitKey };
        submit.Translations = [new DictionaryTranslation(new Language("en-US", "English"), "Send")];
        var service = new FakeDictionaryItemService(new DictionaryItem("Buttons") { Key = ButtonsKey }, submit);

        await Engine(service).SyncAsync([Submit()]);

        Assert.Multiple(() =>
        {
            Assert.That(service.Created, Is.Empty);
            Assert.That(service.Updated, Is.EqualTo(new[] { submit }));
            Assert.That(submit.ItemKey, Is.EqualTo("Submit"));
            Assert.That(submit.Translations.Single().Value, Is.EqualTo("Send"));
        });
    }

    [Test]
    public async Task SyncAsync_ItemWithSameItemKeyButOtherKey_IsReusedNotRecreated()
    {
        // Created before the code declared a GUID (or by hand): Umbraco can't re-key it, so it's used as is.
        var existingButtonsKey = Guid.NewGuid();
        var service = new FakeDictionaryItemService(new DictionaryItem("Buttons") { Key = existingButtonsKey });

        await Engine(service).SyncAsync([Submit()]);

        Assert.That(service.Created.Select(i => (i.ItemKey, i.Key, i.ParentId)), Is.EqualTo(new (string, Guid, Guid?)[]
        {
            ("Submit", SubmitKey, existingButtonsKey),
        }));
    }

    [Test]
    public async Task SyncAsync_ItemUnderOtherParent_IsMovedToTheDeclaredParent()
    {
        var submit = new DictionaryItem("Submit") { Key = SubmitKey };
        var service = new FakeDictionaryItemService(new DictionaryItem("Buttons") { Key = ButtonsKey }, submit);

        await Engine(service).SyncAsync([Submit()]);

        Assert.Multiple(() =>
        {
            Assert.That(service.Moved, Is.EqualTo(new[] { submit }));
            Assert.That(submit.ParentId, Is.EqualTo(ButtonsKey));
            Assert.That(service.Created, Is.Empty);
        });
    }

    [Test]
    public async Task SyncAsync_RenameFreesKeyTextForNewItem_RenamesBeforeCreating()
    {
        // The item now declared as Submit is still called "Cancel" in Umbraco, and a new Cancel is declared.
        // It mustn't be reused for Cancel (its GUID belongs to Submit), and "Cancel" is free only after the rename.
        var oldCancel = new DictionaryItem(ButtonsKey, "Cancel") { Key = SubmitKey };
        var service = new FakeDictionaryItemService(new DictionaryItem("Buttons") { Key = ButtonsKey }, oldCancel);

        await Engine(service).SyncAsync([Cancel(), Submit()]);

        Assert.Multiple(() =>
        {
            Assert.That(oldCancel.ItemKey, Is.EqualTo("Submit"));
            Assert.That(service.Created.Select(i => (i.ItemKey, i.Key, i.ParentId)), Is.EqualTo(new (string, Guid, Guid?)[]
            {
                ("Cancel", CancelKey, ButtonsKey),
            }));
        });
    }

    [Test]
    public async Task PlanAsync_ListsCreatesRenamesAndMoves_WithoutWriting()
    {
        var service = new FakeDictionaryItemService(new DictionaryItem("Submit it") { Key = SubmitKey });

        var plan = await Engine(service).PlanAsync([Submit(), Cancel()]);

        Assert.Multiple(() =>
        {
            Assert.That(plan.ToCreate.Select(i => i.Alias), Is.EqualTo(new[] { "Buttons", "Cancel" }));
            Assert.That(plan.ToUpdate.Select(i => i.Alias), Is.EqualTo(new[] { "Submit" }));
            Assert.That(plan.ToUpdate.Single().Changes, Is.EqualTo(new[]
            {
                "alias 'Submit it' → 'Submit'",
                "parent: move to 'Buttons'",
            }));
            Assert.That(service.Created.Concat(service.Updated).Concat(service.Moved), Is.Empty);
        });
    }

    [Test]
    public async Task SyncAsync_ThenPlanAsync_FindsNothingLeftToChange()
    {
        var service = new FakeDictionaryItemService(
            new DictionaryItem("Submit it") { Key = SubmitKey },
            new DictionaryItem("Buttons") { Key = ButtonsKey });

        await Engine(service).SyncAsync([Submit(), Cancel()]);
        var plan = await Engine(service).PlanAsync([Submit(), Cancel()]);

        Assert.That(plan.ToCreate.Concat(plan.ToUpdate), Is.Empty);
    }

    private sealed class FakeDictionaryItemService(params IDictionaryItem[] existing) : IDictionaryItemService
    {
        private readonly List<IDictionaryItem> _items = [.. existing];

        public List<IDictionaryItem> Created { get; } = [];
        public List<IDictionaryItem> Updated { get; } = [];
        public List<IDictionaryItem> Moved { get; } = [];

        public Task<IDictionaryItem?> GetAsync(Guid id) => Task.FromResult(_items.FirstOrDefault(i => i.Key == id));
        public Task<IDictionaryItem?> GetAsync(string key) => Task.FromResult(_items.FirstOrDefault(i => string.Equals(i.ItemKey, key, StringComparison.OrdinalIgnoreCase)));

        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> CreateAsync(IDictionaryItem dictionaryItem, Guid userKey)
        {
            if (_items.Any(i => string.Equals(i.ItemKey, dictionaryItem.ItemKey, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(Attempt.FailWithStatus(DictionaryItemOperationStatus.DuplicateItemKey, dictionaryItem));

            _items.Add(dictionaryItem);
            Created.Add(dictionaryItem);
            return Task.FromResult(Attempt.SucceedWithStatus(DictionaryItemOperationStatus.Success, dictionaryItem));
        }

        public Task<IEnumerable<IDictionaryItem>> GetManyAsync(params Guid[] ids) => throw new NotImplementedException();
        public Task<IEnumerable<IDictionaryItem>> GetManyAsync(params string[] keys) => throw new NotImplementedException();
        public Task<IEnumerable<IDictionaryItem>> GetChildrenAsync(Guid parentId) => throw new NotImplementedException();
        public Task<IEnumerable<IDictionaryItem>> GetDescendantsAsync(Guid? parentId, string? filter = null) => throw new NotImplementedException();
        public Task<IEnumerable<IDictionaryItem>> GetAtRootAsync() => throw new NotImplementedException();
        public Task<bool> ExistsAsync(string key) => throw new NotImplementedException();
        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> UpdateAsync(IDictionaryItem dictionaryItem, Guid userKey)
        {
            Updated.Add(dictionaryItem);
            return Task.FromResult(Attempt.SucceedWithStatus(DictionaryItemOperationStatus.Success, dictionaryItem));
        }

        public Task<Attempt<IDictionaryItem?, DictionaryItemOperationStatus>> DeleteAsync(Guid id, Guid userKey) => throw new NotImplementedException();
        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> MoveAsync(IDictionaryItem dictionaryItem, Guid? parentId, Guid userKey)
        {
            dictionaryItem.ParentId = parentId;
            Moved.Add(dictionaryItem);
            return Task.FromResult(Attempt.SucceedWithStatus(DictionaryItemOperationStatus.Success, dictionaryItem));
        }

        public Task<int> CountChildrenAsync(Guid parentId) => throw new NotImplementedException();
        public Task<int> CountRootAsync() => throw new NotImplementedException();
        public Task<PagedModel<IDictionaryItem>> GetPagedAsync(Guid? parentId, int skip, int take) => throw new NotImplementedException();
    }
}
