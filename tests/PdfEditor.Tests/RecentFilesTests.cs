using PdfEditor.Core.Recent;

namespace PdfEditor.Tests;

public class RecentFilesTests
{
    private sealed class MemoryStore(params string[] initial) : IRecentFilesStore
    {
        public List<string> Saved { get; private set; } = [.. initial];
        public IReadOnlyList<string> Load() => Saved;
        public void Save(IReadOnlyList<string> paths) => Saved = [.. paths];
    }

    [Fact]
    public void Add_puts_newest_first_without_duplicates_and_saves()
    {
        var store = new MemoryStore();
        var recent = new RecentFiles(store);
        var a = Path.GetFullPath("a.pdf");
        var b = Path.GetFullPath("b.pdf");

        recent.Add(a);
        recent.Add(b);
        recent.Add(a.ToUpperInvariant());

        Assert.Equal(2, recent.Items.Count);
        Assert.Equal(a, recent.Items[0], ignoreCase: true);
        Assert.Equal(recent.Items, store.Saved);
    }

    [Fact]
    public void List_is_capped()
    {
        var recent = new RecentFiles(new MemoryStore(), capacity: 3);

        foreach (var name in new[] { "1", "2", "3", "4" })
            recent.Add($"{name}.pdf");

        Assert.Equal(["4.pdf", "3.pdf", "2.pdf"], recent.Items.Select(Path.GetFileName));
    }

    [Fact]
    public void Remove_and_clear()
    {
        var store = new MemoryStore(@"C:\x.pdf", @"C:\y.pdf");
        var recent = new RecentFiles(store);

        Assert.True(recent.Remove(@"c:\X.PDF"));
        Assert.False(recent.Remove(@"C:\nope.pdf"));
        Assert.Equal([@"C:\y.pdf"], store.Saved);

        recent.Clear();
        Assert.Empty(store.Saved);
    }

    [Fact]
    public void Json_store_round_trips_and_tolerates_bad_files()
    {
        var folder = Path.Combine(Path.GetTempPath(), "PdfEditor.Tests", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "recent.json");
        try
        {
            var store = new JsonRecentFilesStore(file);
            Assert.Empty(store.Load());

            store.Save([@"C:\docs\ação.pdf", @"D:\b.pdf"]);
            Assert.Equal([@"C:\docs\ação.pdf", @"D:\b.pdf"], new JsonRecentFilesStore(file).Load());

            File.WriteAllText(file, "{ not json");
            Assert.Empty(store.Load());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
