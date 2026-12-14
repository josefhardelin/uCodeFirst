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

    private static class Fixture
    {
        public const string Submit = nameof(Submit);
    }

    private static DictionaryItemDefinition Submit() => new(
        typeof(Fixture).GetField(nameof(Fixture.Submit))!,
        "Submit",
        SubmitKey,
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

        Assert.That(service.Created, Is.Empty);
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

    private sealed class FakeDictionaryItemService(params IDictionaryItem[] existing) : IDictionaryItemService
    {
        private readonly List<IDictionaryItem> _items = [.. existing];

        public List<IDictionaryItem> Created { get; } = [];

        public Task<IDictionaryItem?> GetAsync(Guid id) => Task.FromResult(_items.FirstOrDefault(i => i.Key == id));
        public Task<IDictionaryItem?> GetAsync(string key) => Task.FromResult(_items.FirstOrDefault(i => string.Equals(i.ItemKey, key, StringComparison.OrdinalIgnoreCase)));

        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> CreateAsync(IDictionaryItem dictionaryItem, Guid userKey)
        {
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
        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> UpdateAsync(IDictionaryItem dictionaryItem, Guid userKey) => throw new NotImplementedException();
        public Task<Attempt<IDictionaryItem?, DictionaryItemOperationStatus>> DeleteAsync(Guid id, Guid userKey) => throw new NotImplementedException();
        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> MoveAsync(IDictionaryItem dictionaryItem, Guid? parentId, Guid userKey) => throw new NotImplementedException();
        public Task<int> CountChildrenAsync(Guid parentId) => throw new NotImplementedException();
        public Task<int> CountRootAsync() => throw new NotImplementedException();
        public Task<PagedModel<IDictionaryItem>> GetPagedAsync(Guid? parentId, int skip, int take) => throw new NotImplementedException();
    }
}
