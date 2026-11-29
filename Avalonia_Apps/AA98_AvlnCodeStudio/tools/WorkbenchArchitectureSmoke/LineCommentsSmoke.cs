using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AA98_AvlnCodeStudio.UI.Controls;
using AA98_AvlnCodeStudio.UI.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using Microsoft.Extensions.DependencyInjection;
using Project.Explorer.Avalonia.ViewModels;

internal static partial class Program
{
    private static async Task VerifyLineCommentsAsync(IClassicDesktopStyleApplicationLifetime desktop, string fixture)
    {
        const string original = "  α\r\n\t//β\n \t\r\nlast";
        const string changed = "  //α\r\n\t////β\n \t\r\nlast";
        MainWindowViewModel workbench = SmokeApplication.Services!.GetRequiredService<MainWindowViewModel>();
        Window window = desktop.MainWindow!;
        await workbench.OpenWorkspaceFileAsync(Path.Combine(fixture, "Sample.csproj"));
        ProjectExplorerViewModel explorer = workbench.ProjectExplorer!;
        string path = Path.Combine(fixture, "Comments.cs");
        explorer.SelectedItem = FindItem(explorer.RootItems, path);
        await WaitForActiveAsync(workbench, path);
        EditorTabViewModel tab = workbench.ActiveEditorTab;
        await WaitUntilAsync(() => window.GetVisualDescendants().Contains(tab.View), "visible C# editor");
        TextEditor editor = ((EditorTextArea)tab.TextView!).FindControl<TextEditor>("PART_Editor")!;
        Check(tab.IsPreview && !tab.IsDirty && editor.Text == original, "C# fixture did not open as a clean preview.");

        Menu menu = window.GetVisualDescendants().OfType<Menu>().First();
        MenuItem editMenu = menu.Items.OfType<MenuItem>().Single(item => item.Header is "_Edit");
        MenuItem toggle = editMenu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, workbench.ToggleLineCommentsCommandText));
        Check(ReferenceEquals(toggle.Command, workbench.ToggleLineCommentsCommand), "Edit menu is not bound to the comment command.");
        await WaitUntilAsync(() => toggle.Command!.CanExecute(toggle.CommandParameter), "enabled C# comment command");

        editor.Document.UndoStack.ClearAll();
        int blank = original.IndexOf(" \t\r\n", StringComparison.Ordinal);
        editor.CaretOffset = blank;
        toggle.Command!.Execute(toggle.CommandParameter);
        Check(editor.Text == original && !tab.IsDirty && tab.IsPreview && !editor.Document.UndoStack.CanUndo
            && editor.CaretOffset == blank && editor.SelectionLength == 0,
            "A blank-line no-op changed the preview, caret, or undo history.");

        int end = original.IndexOf("last", StringComparison.Ordinal);
        editor.TextArea.Selection = Selection.Create(editor.TextArea, end, 0);
        editor.CaretOffset = 0;
        toggle.Command.Execute(toggle.CommandParameter);
        Check(editor.Text == changed && tab.Editor.Text == changed && tab.IsDirty && !tab.IsPreview,
            "Commenting the selected lines did not update and promote the active preview.");
        Check(editor.SelectionStart == 0 && editor.SelectionLength == end + 4 && editor.CaretOffset == 0,
            "The reverse selection or caret was not preserved across inserted markers.");
        Check(File.ReadAllText(path) == original, "The comment command unexpectedly saved the file.");

        editor.Document.UndoStack.Undo();
        Check(editor.Text == original && tab.Editor.Text == original && !editor.Document.UndoStack.CanUndo,
            "A single undo did not restore the original buffer.");
        editor.Document.UndoStack.Redo();
        Check(editor.Text == changed && tab.Editor.Text == changed, "Redo did not restore the commented buffer.");

        editor.TextArea.Selection = Selection.Create(editor.TextArea, 0, end + 4);
        editor.CaretOffset = end + 4;
        toggle.Command.Execute(toggle.CommandParameter);
        Check(editor.Text == original && editor.SelectionStart == 0 && editor.SelectionLength == end
            && editor.CaretOffset == end, "Uncommenting did not preserve the forward selection and caret.");
        editor.Document.UndoStack.Undo();
        Check(editor.Text == changed, "Uncommenting was not one undoable operation.");
        editor.Document.UndoStack.Redo();
        Check(editor.Text == original, "Redo did not restore the uncommented buffer.");

        editor.TextArea.ClearSelection();
        editor.CaretOffset = end + 2;
        toggle.Command.Execute(toggle.CommandParameter);
        Check(editor.Text == "  α\r\n\t//β\n \t\r\n//last" && editor.SelectionLength == 0
            && editor.CaretOffset == end + 4, "A caret-only toggle changed the wrong line or caret.");
        editor.Document.UndoStack.Undo();
        Check(editor.Text == original, "Undo did not restore the caret-only edit.");

        string otherPath = Path.Combine(fixture, "Comments.txt");
        explorer.SelectedItem = FindItem(explorer.RootItems, otherPath);
        await WaitForActiveAsync(workbench, otherPath);
        Check(!toggle.Command.CanExecute(toggle.CommandParameter), "The comment command was enabled for a text file.");
        Check(workbench.ActiveEditorTab.Editor.Text == "plain text", "Switching documents changed the text file.");
        Console.WriteLine("C# line comments: real workbench menu command, selections, preview, no-op and undo/redo verified.");
    }
}
