using System;
using AA98_AvlnCodeStudio.Editor.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AA98_AvlnCodeStudio.Editor.Tests.Services;

[TestClass]
public sealed class LineCommentToggleTests
{
    [TestMethod]
    public void MixedLinesAndEndAtNextLineStartPreserveTerminatorsAndUntouchedText()
    {
        const string text = "  α\r\n\t//β\n \t\r  γ\r\nlast";
        int end = text.IndexOf("last", StringComparison.Ordinal);
        Assert.AreEqual("  //α\r\n\t////β\n \t\r  //γ\r\nlast", Apply(text, 1, end));
        Assert.AreEqual(Apply(text, 1, end), Apply(text, end, 1));
    }

    [TestMethod]
    public void AllCommentedRemoveExactlyOneMarkerAndKeepWhitespace()
    {
        const string text = "\t////α\r\n  //β\n \t\r//γ";
        Assert.AreEqual("\t//α\r\n  β\n \t\rγ", Apply(text, 0, text.Length));
    }

    [TestMethod]
    public void CaretTargetsOnlyItsLineAndEmptyLinesAreNoOps()
    {
        Assert.AreEqual("x\r\n  //🧪\ry", Apply("x\r\n  🧪\ry", 6, 6));
        Assert.AreEqual(0, LineCommentToggle.Plan("", 0, 0).Count);
        Assert.AreEqual(0, LineCommentToggle.Plan("x\n \t\nz", 3, 3).Count);
        Assert.AreEqual(0, LineCommentToggle.Plan("x\n", 2, 2).Count);
    }

    [TestMethod]
    public void OffsetMappingClampsRemovedMarkersAndTracksInsertions()
    {
        var add = LineCommentToggle.Plan(" a\nb", 0, 4);
        Assert.AreEqual(3, LineCommentToggle.MapOffset(1, add));
        Assert.AreEqual(8, LineCommentToggle.MapOffset(4, add));
        var remove = LineCommentToggle.Plan(" //a\n//b", 0, 8);
        Assert.AreEqual(1, LineCommentToggle.MapOffset(2, remove));
        Assert.AreEqual(4, LineCommentToggle.MapOffset(8, remove));
    }

    private static string Apply(string text, int anchor, int caret)
    {
        var edits = LineCommentToggle.Plan(text, anchor, caret);
        for (int i = edits.Count - 1; i >= 0; i--)
        {
            var edit = edits[i];
            text = text.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Text);
        }
        return text;
    }
}
