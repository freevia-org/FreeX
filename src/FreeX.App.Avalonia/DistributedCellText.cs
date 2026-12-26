using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using CellVerticalAlignment = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>Arranges worksheet lines and words using the native text shaper.</summary>
internal static class DistributedCellText
{
    public static Control Create(TextBlock source, double contentWidth, double contentHeight,
        bool horizontalDistributed, CellVerticalAlignment? verticalAlignment)
    {
        source.Measure(new Size(Math.Max(1, contentWidth), double.PositiveInfinity));
        var lines = source.TextLayout.TextLines;
        if (lines.Count <= 1 && !horizontalDistributed)
            return source;

        var runs = source.Inlines?.OfType<Run>().ToArray() ?? [];
        var text = runs.Length > 0 ? string.Concat(runs.Select(run => run.Text)) : source.Text ?? "";
        var width = Math.Max(1, contentWidth - source.Margin.Left - source.Margin.Right);

        TextBlock MakeBlock(int start, int length, TextAlignment alignment)
        {
            var block = new TextBlock
            {
                FontFamily = source.FontFamily,
                FontSize = source.FontSize,
                FontWeight = source.FontWeight,
                FontStyle = source.FontStyle,
                Foreground = source.Foreground,
                TextDecorations = source.TextDecorations,
                FlowDirection = source.FlowDirection,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = alignment
            };
            if (runs.Length == 0)
                block.Text = text.Substring(start, length);
            else
            {
                var offset = 0;
                foreach (var run in runs)
                {
                    var runText = run.Text ?? "";
                    var from = Math.Max(start, offset);
                    var to = Math.Min(start + length, offset + runText.Length);
                    if (to > from)
                        block.Inlines!.Add(new Run
                        {
                            Text = runText.Substring(from - offset, to - from),
                            FontFamily = run.FontFamily,
                            FontSize = run.FontSize,
                            FontWeight = run.FontWeight,
                            FontStyle = run.FontStyle,
                            Foreground = run.Foreground,
                            TextDecorations = run.TextDecorations,
                            BaselineAlignment = run.BaselineAlignment
                        });
                    offset += runText.Length;
                }
            }
            return block;
        }

        Control MakeLine(int start, int length, bool expand, double lineHeight)
        {
            var end = start + length;
            var spaces = 0;
            for (var index = start; index < end; index++)
                if (text[index] == ' ')
                    spaces++;
            if (!expand || spaces == 0 || text.AsSpan(start, length).Trim(' ').IndexOf(' ') < 0)
            {
                var block = MakeBlock(start, length, horizontalDistributed ? TextAlignment.Center : source.TextAlignment);
                block.MinHeight = lineHeight;
                return block;
            }

            // The native bidi resolver returns runs in left-to-right visual order.
            // Expand spaces within those runs before arranging the fragments. Keeping
            // spaces separate puts the added width on the correct side of RTL text.
            if (MacOsBidiLayout.TryGetVisualRuns(text.Substring(start, length),
                    source.FlowDirection == FlowDirection.RightToLeft) is { } visualRuns)
            {
                var visualFragments = new List<(TextBlock Block, bool Space, double Width)>();
                foreach (var visual in visualRuns)
                {
                    var runFragments = new List<(TextBlock Block, bool Space, double Width)>();
                    var stop = start + visual.Start + visual.Length;
                    for (var index = start + visual.Start; index < stop;)
                    {
                        var isSpace = text[index] == ' ';
                        var next = isSpace ? index + 1 : text.IndexOf(' ', index, stop - index);
                        if (next < 0) next = stop;
                        var block = MakeBlock(index, next - index, TextAlignment.Left);
                        block.FlowDirection = visual.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                        block.Measure(Size.Infinity);
                        runFragments.Add((block, isSpace, block.TextLayout.WidthIncludingTrailingWhitespace));
                        index = next;
                    }
                    if (visual.RightToLeft) runFragments.Reverse();
                    visualFragments.AddRange(runFragments);
                }

                var remainingWidth = width - visualFragments.Sum(fragment => fragment.Width);
                if (remainingWidth > 0)
                {
                    var visualRow = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, Height = lineHeight
                    };
                    var visualBaseline = visualFragments.Max(fragment => fragment.Block.TextLayout.TextLines[0].Baseline);
                    foreach (var (block, isSpace, fragmentWidth) in visualFragments)
                    {
                        block.Width = fragmentWidth + (isSpace ? remainingWidth / spaces : 0);
                        block.Margin = new Thickness(0, Math.Max(0, visualBaseline - block.TextLayout.TextLines[0].Baseline), 0, 0);
                        visualRow.Children.Add(block);
                    }
                    return visualRow;
                }
            }

            // Keep the original spaces and their run formatting. Each space receives an
            // equal share of the extra width, including spaces in consecutive groups.
            var fragments = new List<(TextBlock Block, int Spaces, double Width)>();
            for (var index = start; index < end;)
            {
                var space = text.IndexOf(' ', index, end - index);
                var next = space < 0 ? end : space + 1;
                var block = MakeBlock(index, next - index,
                    source.FlowDirection == FlowDirection.RightToLeft ? TextAlignment.Right : TextAlignment.Left);
                block.Measure(Size.Infinity);
                fragments.Add((block, space < 0 ? 0 : 1, block.TextLayout.WidthIncludingTrailingWhitespace));
                index = next;
            }

            var remaining = width - fragments.Sum(fragment => fragment.Width);
            if (remaining <= 0)
                return MakeBlock(start, length, horizontalDistributed ? TextAlignment.Center : source.TextAlignment);

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                FlowDirection = source.FlowDirection,
                Height = lineHeight
            };
            var baseline = fragments.Max(fragment => fragment.Block.TextLayout.TextLines[0].Baseline);
            foreach (var (block, fragmentSpaces, fragmentWidth) in fragments)
            {
                block.Width = fragmentWidth + remaining * fragmentSpaces / spaces;
                block.Margin = new Thickness(0, Math.Max(0, baseline - block.TextLayout.TextLines[0].Baseline), 0, 0);
                row.Children.Add(block);
            }
            return row;
        }

        // Visual rows are already ordered left to right. An RTL parent would mirror
        // their placement a second time. Individual text blocks retain their direction.
        var hasVisualRuns = lines.Any(line => line.FirstTextSourceIndex >= 0 &&
            line.FirstTextSourceIndex <= text.Length &&
            MacOsBidiLayout.TryGetVisualRuns(text.Substring(line.FirstTextSourceIndex,
                Math.Min(line.Length, text.Length - line.FirstTextSourceIndex)),
                source.FlowDirection == FlowDirection.RightToLeft) is not null);
        var panel = new StackPanel
        {
            Margin = source.Margin,
            VerticalAlignment = source.VerticalAlignment,
            FlowDirection = hasVisualRuns ? FlowDirection.LeftToRight : source.FlowDirection,
            ClipToBounds = true
        };
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var start = line.FirstTextSourceIndex;
            if (start < 0 || start > text.Length)
                return source;
            var length = Math.Min(line.Length, text.Length - start);
            while (length > 0 && text[start + length - 1] is ' ' or '\r' or '\n')
                length--;
            var next = i + 1 < lines.Count ? lines[i + 1].FirstTextSourceIndex : text.Length;
            var softBreak = i + 1 < lines.Count && next >= start + length &&
                !text.AsSpan(start + length, next - start - length).ContainsAny('\r', '\n');
            panel.Children.Add(MakeLine(start, length,
                horizontalDistributed || source.TextAlignment == TextAlignment.Justify && softBreak, line.Height));
        }
        if (verticalAlignment is CellVerticalAlignment.Justify or CellVerticalAlignment.Distributed && lines.Count > 1)
        {
            var available = Math.Max(0, contentHeight - source.Margin.Top - source.Margin.Bottom);
            var naturalHeight = lines.Sum(line => line.Height);
            panel.Spacing = Math.Max(0, available - naturalHeight) / (lines.Count - 1);
            panel.VerticalAlignment = VerticalAlignment.Top;
        }
        return panel;
    }
}
