using PdfEditor.Core.Commands;

namespace PdfEditor.Tests;

public class CommandHistoryTests
{
    private sealed class AppendCommand(List<string> target, string value) : IDocumentCommand
    {
        public string Description => $"Append {value}";
        public void Execute() => target.Add(value);
        public void Undo() => target.RemoveAt(target.Count - 1);
    }

    [Fact]
    public void Undo_and_redo_restore_state()
    {
        var items = new List<string>();
        var history = new CommandHistory();

        history.Execute(new AppendCommand(items, "a"));
        history.Execute(new AppendCommand(items, "b"));
        history.Undo();

        Assert.Equal(["a"], items);
        Assert.True(history.CanRedo);

        history.Redo();
        Assert.Equal(["a", "b"], items);
    }

    [Fact]
    public void New_command_clears_redo_and_save_clears_dirty()
    {
        var items = new List<string>();
        var history = new CommandHistory();

        history.Execute(new AppendCommand(items, "a"));
        history.Undo();
        history.Execute(new AppendCommand(items, "c"));

        Assert.False(history.CanRedo);
        Assert.True(history.IsDirty);

        history.MarkSaved();
        Assert.False(history.IsDirty);
    }
}
