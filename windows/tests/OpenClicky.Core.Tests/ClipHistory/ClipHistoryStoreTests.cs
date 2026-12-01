using System.Text;
using OpenClicky.Core.ClipHistory;

namespace OpenClicky.Core.Tests.ClipHistory;

public sealed class ClipHistoryStoreTests
{
    private DateTimeOffset clock = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));
    private readonly MemoryClipHistoryStorage storage = new();

    private ClipHistoryStore NewStore() => new(storage, () => clock);

    private static ClipHistorySettings Settings(int maxItems = 200, int retentionDays = 30) =>
        ClipHistorySettings.Default with { MaxItems = maxItems, RetentionDays = retentionDays };

    private static ClipCapture Text(string text, string? app = null) => ClipCapture.FromText(text, app, app);

    private static ClipCapture Image(int bytes, byte seed = 1) => new()
    {
        Kind = ClipKind.Image,
        Png = Enumerable.Repeat(seed, bytes).ToArray(),
        ImageWidth = 10,
        ImageHeight = 20,
    };

    [Fact]
    public void KeepsNewestFirstAndRecognisesLinks()
    {
        var store = NewStore();
        store.Add(Text("bonjour"), Settings());
        clock = clock.AddMinutes(1);
        store.Add(Text("https://exemple.fr/page"), Settings());
        Assert.Equal(["exemple.fr/page", "bonjour"], store.Items.Select(item => item.Title));
        Assert.Equal(ClipKind.Link, store.Items[0].Kind);
    }

    [Fact]
    public void CopyingAgainMovesUpWithSameIdAndPin()
    {
        var store = NewStore();
        var first = store.Add(Text("facture 42"), Settings());
        store.SetPinned(first.Id, true);
        clock = clock.AddMinutes(1);
        store.Add(Text("autre chose"), Settings());
        clock = clock.AddMinutes(1);
        var again = store.Add(Text("facture 42"), Settings());
        Assert.Equal(first.Id, again.Id);
        Assert.True(again.Pinned);
        Assert.Equal(2, again.CopyCount);
        Assert.Equal(2, store.Count);
        Assert.Equal(first.Id, store.Items[0].Id);
    }

    [Fact]
    public void ItemLimitRemovesOldestButNeverPinned()
    {
        var store = NewStore();
        var pinned = store.Add(Text("épinglé"), Settings(maxItems: 10));
        store.SetPinned(pinned.Id, true);
        for (var i = 0; i < 15; i++)
        {
            clock = clock.AddSeconds(1);
            store.Add(Text($"copie {i}"), Settings(maxItems: 10));
        }
        Assert.Equal(11, store.Count);
        Assert.Contains(store.Items, item => item.Id == pinned.Id);
        Assert.DoesNotContain(store.Items, item => item.Text == "copie 4");
        Assert.Contains(store.Items, item => item.Text == "copie 5");
    }

    [Fact]
    public void RetentionRemovesOldUnpinnedCopies()
    {
        var store = NewStore();
        var old = store.Add(Text("vieux"), Settings());
        var kept = store.Add(Text("gardé"), Settings());
        store.SetPinned(kept.Id, true);
        clock = clock.AddDays(8);
        store.Add(Text("récent"), Settings());
        Assert.Equal(1, store.Prune(Settings(retentionDays: 7)));
        Assert.Null(store.Get(old.Id));
        Assert.NotNull(store.Get(kept.Id));
        // 0 = no time limit.
        clock = clock.AddDays(400);
        Assert.Equal(0, store.Prune(Settings(retentionDays: 0)));
    }

    [Fact]
    public void ImagesAreStoredApartAndDeletedWithTheirItem()
    {
        var store = NewStore();
        var image = store.Add(Image(100), Settings(), thumbnailPng: [9, 9]);
        Assert.Equal(100, store.ReadImage(image.Id)!.Length);
        Assert.NotNull(storage.ThumbnailPath(image.Id));
        Assert.Equal(100, image.ImageBytes);
        Assert.Equal("Image 10 × 20", image.Title);
        Assert.True(store.Delete(image.Id));
        Assert.Null(storage.ReadImage(image.Id));
        Assert.Null(storage.ThumbnailPath(image.Id));
    }

    [Fact]
    public void ImageBudgetDropsTheOldestImages()
    {
        var store = NewStore();
        var size = (int)(ClipHistoryStore.ImageBudgetBytes / 2) - 10;
        var first = store.Add(Image(size, 1), Settings());
        store.Add(Image(size, 2), Settings());
        store.Add(Image(size, 3), Settings());
        Assert.Null(store.Get(first.Id));
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void ClearRemovesEverythingOrKeepsPinned()
    {
        var store = NewStore();
        var pinned = store.Add(Text("a"), Settings());
        store.SetPinned(pinned.Id, true);
        store.Add(Text("b"), Settings());
        store.Add(Image(10), Settings());
        Assert.Equal(2, store.Clear(keepPinned: true));
        Assert.Single(store.Items);
        Assert.Equal(1, store.Clear());
        Assert.Equal(0, store.Count);
        Assert.Empty(storage.StoredImages());
    }

    [Fact]
    public void SavesOnlyWhenChangedAndLoadsBack()
    {
        var store = NewStore();
        Assert.False(store.Save());
        var item = store.Add(Text("ligne 1\nligne 2", "notepad.exe"), Settings());
        store.SetPinned(item.Id, true);
        Assert.True(store.Save());
        Assert.False(store.Save());
        Assert.Equal(1, storage.IndexWrites);

        var reloaded = new ClipHistoryStore(storage, () => clock);
        reloaded.Load();
        var back = Assert.Single(reloaded.Items);
        Assert.Equal(item.Id, back.Id);
        Assert.True(back.Pinned);
        Assert.Equal("ligne 1\nligne 2", back.Text);
        Assert.Equal("notepad.exe", back.SourceApp);
        Assert.Equal("ligne 1", back.Title);
        Assert.Equal(ClipStoreProblem.None, reloaded.Problem);
        Assert.Contains("\"format\":\"pleycompanion-clipboard-history\"", Encoding.UTF8.GetString(storage.Index!));
    }

    [Fact]
    public void UnreadableListIsSetAsideAndTheStoreStartsEmpty()
    {
        storage.Index = Encoding.UTF8.GetBytes("pas du json");
        var store = NewStore();
        store.Load();
        Assert.Equal(0, store.Count);
        Assert.Equal(ClipStoreProblem.Unreadable, store.Problem);
        Assert.Equal(1, storage.SetAsideCount);
        store.Add(Text("x"), Settings());
        Assert.True(store.Save());
    }

    [Fact]
    public void NewerFormatIsReadButNeverWritten()
    {
        var id = Guid.NewGuid();
        storage.Index = Encoding.UTF8.GetBytes(
            $$"""{"format":"pleycompanion-clipboard-history","version":9,"items":[{"id":"{{id}}","kind":"Text","text":"futur","fingerprint":"AB","copiedAt":"2026-12-01T10:00:00+01:00"},{"id":"{{Guid.NewGuid()}}","kind":"Hologram","fingerprint":"CD","copiedAt":"2026-12-01T10:00:00+01:00"}]}""");
        var store = NewStore();
        store.Load();
        Assert.Equal(ClipStoreProblem.NewerFormat, store.Problem);
        Assert.True(store.IsReadOnly);
        Assert.Equal(id, Assert.Single(store.Items).Id);
        Assert.Throws<InvalidOperationException>(() => store.Add(Text("y"), Settings()));
        Assert.False(store.Delete(id));
        Assert.Equal(0, store.Clear());
        Assert.Equal(0, store.Prune(Settings(retentionDays: 1)));
        Assert.False(store.Save());
        Assert.Equal(0, storage.IndexWrites);
    }

    [Fact]
    public void ImagesOfAListSetAsideAreKept()
    {
        var image = Guid.NewGuid();
        storage.WriteImage(image, [1]);
        storage.Index = Encoding.UTF8.GetBytes("abîmé");
        var store = NewStore();
        store.Load();
        store.RemoveOrphanImages();
        Assert.NotNull(storage.ReadImage(image));
    }

    [Fact]
    public void OrphanImagesAreRemoved()
    {
        var orphan = Guid.NewGuid();
        storage.WriteImage(orphan, [1, 2, 3]);
        var store = NewStore();
        var kept = store.Add(Image(5), Settings());
        store.RemoveOrphanImages();
        Assert.Null(storage.ReadImage(orphan));
        Assert.NotNull(storage.ReadImage(kept.Id));
    }

    [Fact]
    public void FileStorageProtectsWhatItWrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "pley-clips-" + Guid.NewGuid().ToString("N"));
        try
        {
            var protector = new XorProtector();
            var files = new FileClipHistoryStorage(directory, protector);
            var store = new ClipHistoryStore(files, () => clock);
            store.Add(Text("secret de fabrication"), Settings());
            var image = store.Add(Image(50), Settings(), [7]);
            store.Save();
            var raw = File.ReadAllBytes(Path.Combine(directory, "history.dat"));
            Assert.DoesNotContain("fabrication", Encoding.UTF8.GetString(raw));
            var reloaded = new ClipHistoryStore(new FileClipHistoryStorage(directory, protector), () => clock);
            reloaded.Load();
            Assert.Equal(2, reloaded.Count);
            Assert.Equal(50, reloaded.ReadImage(image.Id)!.Length);
            Assert.NotNull(files.ThumbnailPath(image.Id));
            Assert.Equal(2, files.StoredImages().Count + 1);
            reloaded.Clear();
            Assert.Empty(files.StoredImages());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class XorProtector : IClipDataProtector
    {
        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] data) => Protect(data);
    }
}
