using PdfEditor.Core.Commands;
using PdfEditor.Core.Editing;

namespace PdfEditor.Tests;

public class WorkingDocumentTests
{
    private static byte[] V(byte b) => [b];

    [Fact]
    public void Apply_undo_redo_swap_snapshots_and_raise_content_changed()
    {
        var doc = new WorkingDocument(V(1), "C:\\x\\a.pdf");
        var changes = 0;
        doc.ContentChanged += (_, _) => changes++;

        doc.Apply("one", V(2));
        doc.Apply("two", V(3));
        doc.History.Undo();
        Assert.Equal(V(2), doc.Bytes);
        doc.History.Undo();
        Assert.Equal(V(1), doc.Bytes);
        doc.History.Redo();
        Assert.Equal(V(2), doc.Bytes);
        Assert.Equal("two", doc.History.RedoDescription);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void Opened_file_is_clean_new_document_is_dirty()
    {
        Assert.False(new WorkingDocument(V(1), "C:\\x\\a.pdf").IsDirty);
        var created = new WorkingDocument(V(1), null);
        Assert.True(created.IsDirty);
        Assert.Equal("Untitled.pdf", created.DisplayName);
        Assert.False(created.Save());
    }

    [Fact]
    public void Undo_back_to_the_saved_state_is_clean_again()
    {
        var doc = new WorkingDocument(V(1), "C:\\x\\a.pdf");
        doc.Apply("edit", V(2));
        Assert.True(doc.IsDirty);
        doc.History.Undo();
        Assert.False(doc.IsDirty);
        doc.History.Redo();
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void Save_as_writes_bytes_and_becomes_clean()
    {
        using var temp = new TempPdf();
        var doc = new WorkingDocument(V(1), null);
        doc.Apply("edit", [1, 2, 3]);

        doc.SaveAs(temp.FilePath);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(temp.FilePath));
        Assert.False(doc.IsDirty);
        Assert.Equal(Path.GetFileName(temp.FilePath), doc.DisplayName);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(temp.FilePath)!, $".{Path.GetFileName(temp.FilePath)}*.tmp"));

        doc.Apply("more", [4]);
        Assert.True(doc.Save());
        Assert.Equal([4], File.ReadAllBytes(temp.FilePath));
    }

    [Fact]
    public void History_saved_state_lost_after_branching_stays_dirty()
    {
        var history = new CommandHistory();
        var items = new List<int>();
        history.Execute(new Add(items, 1));
        history.Execute(new Add(items, 2));
        history.MarkSaved();
        history.Undo();
        history.Execute(new Add(items, 3)); // the saved state [1,2] is gone

        Assert.True(history.IsDirty);
        history.Undo();
        Assert.True(history.IsDirty); // [1] was never saved
    }

    [Fact]
    public void History_keeps_at_most_max_steps_and_max_bytes()
    {
        var byCount = new CommandHistory { MaxSteps = 3 };
        var items = new List<int>();
        for (var i = 0; i < 5; i++) byCount.Execute(new Add(items, i));
        var undone = 0;
        while (byCount.CanUndo) { byCount.Undo(); undone++; }
        Assert.Equal(3, undone);
        Assert.Equal([0, 1], items);

        var byBytes = new CommandHistory { MaxBytes = 250 };
        var doc = new List<int>();
        for (var i = 0; i < 5; i++) byBytes.Execute(new Add(doc, i, size: 100));
        undone = 0;
        while (byBytes.CanUndo) { byBytes.Undo(); undone++; }
        Assert.Equal(2, undone);
    }

    private sealed class Add(List<int> target, int value, long size = 0) : IDocumentCommand, ISizedCommand
    {
        public string Description => $"Add {value}";
        public long SizeBytes => size;
        public void Execute() => target.Add(value);
        public void Undo() => target.RemoveAt(target.Count - 1);
    }
}

public class PageRangesTests
{
    [Theory]
    [InlineData("1", new[] { 0 })]
    [InlineData("1-3, 5", new[] { 0, 1, 2, 4 })]
    [InlineData(" 3 - 1 ", new[] { 0, 1, 2 })]
    [InlineData("8-", new[] { 7, 8, 9 })]
    [InlineData("-2;5", new[] { 0, 1, 4 })]
    [InlineData("2,2,1", new[] { 0, 1 })]
    public void Parses_ranges(string text, int[] expected)
    {
        Assert.Equal(expected, PageRanges.Parse(text, 10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("a-b")]
    [InlineData("1.5")]
    public void Rejects_bad_ranges(string text)
    {
        Assert.Throws<FormatException>(() => PageRanges.Parse(text, 10));
    }

    [Fact]
    public void Groups_keep_typed_order_and_chunks_split_evenly()
    {
        var groups = PageRanges.ParseGroups("4-5, 1", 5);
        Assert.Equal([3, 4], groups[0]);
        Assert.Equal([0], groups[1]);

        var chunks = PageRanges.Chunks(5, 2);
        Assert.Equal(3, chunks.Count);
        Assert.Equal([4], chunks[2]);
    }

    [Fact]
    public void Formats_indexes_compactly()
    {
        Assert.Equal("1-3, 5, 7-8", PageRanges.Format([7, 0, 1, 2, 4, 6]));
    }
}
