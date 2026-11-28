using System;
using System.Collections.Generic;

namespace AA98_AvlnCodeStudio.Editor.Services;

/// <summary>Plans a line-based // toggle without interpreting C# syntax.</summary>
public static class LineCommentToggle
{
    public readonly record struct Edit(int Offset, int Length, string Text);

    public static IReadOnlyList<Edit> Plan(string text, int anchor, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (anchor < 0 || anchor > text.Length || caret < 0 || caret > text.Length)
            throw new ArgumentOutOfRangeException(nameof(anchor));

        int start = Math.Min(anchor, caret);
        int end = Math.Max(anchor, caret);
        int lineStart = start;
        while (lineStart > 0 && text[lineStart - 1] != '\r' && text[lineStart - 1] != '\n')
            lineStart--;

        List<int> positions = [];
        bool allCommented = true;
        int line = lineStart;
        while (true)
        {
            int lineEnd = line;
            while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n')
                lineEnd++;
            int content = line;
            while (content < lineEnd && char.IsWhiteSpace(text[content]))
                content++;
            if (content < lineEnd)
            {
                positions.Add(content);
                allCommented &= content + 1 < lineEnd && text[content] == '/' && text[content + 1] == '/';
            }

            if (lineEnd == text.Length)
                break;
            int next = lineEnd + (text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n' ? 2 : 1);
            if (start == end || next >= end)
                break;
            line = next;
        }

        List<Edit> edits = new(positions.Count);
        foreach (int position in positions)
            edits.Add(allCommented ? new Edit(position, 2, string.Empty) : new Edit(position, 0, "//"));
        return edits;
    }

    /// <summary>Maps a UTF-16 offset through an ordered edit plan, with insertion affinity to the right.</summary>
    public static int MapOffset(int offset, IReadOnlyList<Edit> edits)
    {
        int delta = 0;
        foreach (Edit edit in edits)
        {
            if (offset < edit.Offset)
                break;
            if (offset < edit.Offset + edit.Length)
                return edit.Offset + delta;
            delta += edit.Text.Length - edit.Length;
        }
        return offset + delta;
    }
}
