using FreeP.Core.Model;

namespace FreeP.App.Compositor;

// The notes pane is a plain-text control. Match its old and new text before rebuilding
// the body so authored runs stay attached to their text rather than to character offsets.
internal static class SpeakerNotesTextEditPlanner
{
    private sealed record RunSpan(Run Run, int Start, int Length);

    internal static TextBody? Build(string? text, TextBody? existing)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var updated = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var paragraphs = existing?.Paragraphs.ToArray() ?? Array.Empty<Paragraph>();
        var spans = new List<RunSpan>();
        var emptyRichRuns = new List<(Run Run, int Offset)>();
        var starts = new List<int>();
        var original = new System.Text.StringBuilder();
        foreach (var paragraph in paragraphs)
        {
            if (starts.Count > 0)
                original.Append('\n');
            starts.Add(original.Length);
            foreach (var run in paragraph.Runs)
            {
                if (run.Text.Length > 0)
                    spans.Add(new RunSpan(run, original.Length, run.Text.Length));
                else if (HasPayload(run))
                    emptyRichRuns.Add((run, original.Length));
                original.Append(run.Text);
            }
        }

        var oldText = original.ToString();
        if (string.Equals(oldText, updated, StringComparison.Ordinal))
            return TextBodyModelCloner.CloneTextBody(existing);

        var matches = MatchCharacters(oldText, updated);
        var body = TextBodyModelCloner.CloneTextBody(existing) ?? new TextBody();
        body.Paragraphs.Clear();

        // Index source runs by character, leaving paragraph separators unassigned.
        var sourceAt = new RunSpan?[oldText.Length];
        foreach (var span in spans)
            Array.Fill(sourceAt, span, span.Start, span.Length);

        var emptyAt = new Dictionary<int, List<Run>>();
        if (emptyRichRuns.Count > 0)
        {
            var newAt = new int[oldText.Length];
            Array.Fill(newAt, -1);
            for (var i = 0; i < matches.Length; i++)
                if (matches[i] >= 0)
                    newAt[matches[i]] = i;
            foreach (var (run, offset) in emptyRichRuns)
            {
                var anchor = offset < newAt.Length && newAt[offset] >= 0 ? newAt[offset]
                    : offset > 0 && newAt[offset - 1] >= 0 ? newAt[offset - 1] + 1
                    : newAt.Length == 0 ? 0 : -1;
                if (anchor < 0)
                    continue;
                if (!emptyAt.TryGetValue(anchor, out var runs))
                    emptyAt[anchor] = runs = new List<Run>();
                runs.Add(run);
            }
        }

        var lineStart = 0;
        var lineIndex = 0;
        while (lineStart <= updated.Length)
        {
            var lineEnd = updated.IndexOf('\n', lineStart);
            // A matched newline inside a run is an authored soft break, not a paragraph.
            while (lineEnd >= 0 && matches[lineEnd] >= 0
                && sourceAt[matches[lineEnd]] is { } breakSpan
                && breakSpan.Run.Text == "\n")
                lineEnd = updated.IndexOf('\n', lineEnd + 1);
            if (lineEnd < 0)
                lineEnd = updated.Length;

            var oldAnchor = -1;
            for (var i = lineStart; i < lineEnd && oldAnchor < 0; i++)
                oldAnchor = matches[i];
            if (oldAnchor < 0 && lineStart > 0 && matches[lineStart - 1] >= 0)
                oldAnchor = matches[lineStart - 1] + 1;
            var paragraphIndex = Math.Min(lineIndex, paragraphs.Length - 1);
            if (oldAnchor >= 0)
            {
                var index = starts.BinarySearch(oldAnchor);
                paragraphIndex = Math.Max(0, index < 0 ? ~index - 1 : index);
            }
            var paragraph = paragraphIndex >= 0 && paragraphIndex < paragraphs.Length
                ? TextBodyModelCloner.CloneParagraph(paragraphs[paragraphIndex])
                : new Paragraph();
            paragraph.Runs.Clear();

            RunSpan? lastPlainSource = null;
            RunSpan? precedingSource = null;
            void AppendEmptyRuns(int offset)
            {
                if (!emptyAt.TryGetValue(offset, out var runs))
                    return;
                foreach (var run in runs)
                    paragraph.Runs.Add(TextBodyModelCloner.CloneRun(run));
                lastPlainSource = null;
            }
            for (var i = lineStart; i < lineEnd;)
            {
                AppendEmptyRuns(i);
                var start = i;
                var old = matches[i];
                var span = old >= 0 ? sourceAt[old] : null;
                if (span is not null)
                {
                    i++;
                    while (i < lineEnd && !emptyAt.ContainsKey(i) && matches[i] == old + i - start
                        && ReferenceEquals(sourceAt[matches[i]], span))
                        i++;
                    precedingSource = span;
                }
                else
                {
                    i++;
                    while (i < lineEnd && !emptyAt.ContainsKey(i) && matches[i] < 0)
                        i++;
                }

                var value = updated.Substring(start, i - start);
                var atomic = span is not null && HasAtomicPayload(span.Run);
                var whole = span is not null && old == span.Start && value.Length == span.Length;
                var keepPayload = span is not null && (!atomic || whole);
                if (keepPayload && HasPayload(span!.Run))
                {
                    var rich = TextBodyModelCloner.CloneRun(span.Run);
                    rich.Text = value;
                    paragraph.Runs.Add(rich);
                    lastPlainSource = null;
                    continue;
                }

                var template = span ?? precedingSource;
                if (template is null)
                {
                    for (var next = i; next < lineEnd && template is null; next++)
                        if (matches[next] >= 0)
                            template = sourceAt[matches[next]];
                }
                if (paragraph.Runs.Count > 0 && ReferenceEquals(lastPlainSource, template)
                    && !HasPayload(paragraph.Runs[^1]))
                {
                    paragraph.Runs[^1].Text += value;
                }
                else
                {
                    var plain = template is null ? new Run() : TextBodyModelCloner.CloneRun(template.Run);
                    ClearPayload(plain);
                    plain.Text = value;
                    paragraph.Runs.Add(plain);
                }
                lastPlainSource = template;
            }

            AppendEmptyRuns(lineEnd);
            body.Paragraphs.Add(paragraph);
            if (lineEnd == updated.Length)
                break;
            lineStart = lineEnd + 1;
            lineIndex++;
        }
        return body;
    }

    private static bool HasAtomicPayload(Run run) =>
        run.Field is not null || run.Math is not null || run.InlineImage is not null
        || run.InlineOleObject is not null || run.InlineTable is not null;

    private static bool HasPayload(Run run) => HasAtomicPayload(run) || run.Hyperlink is not null;

    private static void ClearPayload(Run run)
    {
        run.InlineImage = null;
        run.InlineImageWidthEmu = null;
        run.InlineImageHeightEmu = null;
        run.InlineOleObject = null;
        run.InlineTable = null;
        run.Hyperlink = null;
        run.Field = null;
        run.Math = null;
    }

    // Match the common edges first (the usual keystroke), then a bounded LCS for
    // replacements with multiple edits. Large replacements retain only the edges.
    private static int[] MatchCharacters(string original, string updated)
    {
        var matches = new int[updated.Length];
        Array.Fill(matches, -1);
        var prefix = 0;
        while (prefix < original.Length && prefix < updated.Length && original[prefix] == updated[prefix])
        {
            matches[prefix] = prefix;
            prefix++;
        }
        if (prefix > 0 && prefix < original.Length && char.IsHighSurrogate(original[prefix - 1]))
            matches[--prefix] = -1;

        var suffix = 0;
        while (suffix < original.Length - prefix && suffix < updated.Length - prefix
            && original[original.Length - suffix - 1] == updated[updated.Length - suffix - 1])
            suffix++;
        if (suffix > 0 && suffix < original.Length && char.IsLowSurrogate(original[original.Length - suffix]))
            suffix--;
        for (var i = 0; i < suffix; i++)
            matches[updated.Length - suffix + i] = original.Length - suffix + i;

        var a = original.Length - prefix - suffix;
        var b = updated.Length - prefix - suffix;
        if (a == 0 || b == 0 || (long)(a + 1) * (b + 1) > 1_000_000)
            return matches;

        var lengths = new int[a + 1, b + 1];
        for (var i = a - 1; i >= 0; i--)
            for (var j = b - 1; j >= 0; j--)
                lengths[i, j] = original[prefix + i] == updated[prefix + j]
                    ? 1 + lengths[i + 1, j + 1]
                    : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
        for (int i = 0, j = 0; i < a && j < b;)
        {
            if (original[prefix + i] == updated[prefix + j])
            {
                matches[prefix + j] = prefix + i;
                i++;
                j++;
            }
            else if (lengths[i + 1, j] >= lengths[i, j + 1])
                i++;
            else
                j++;
        }

        // Do not preserve half of a surrogate pair as an authored span.
        for (var i = 0; i < matches.Length; i++)
        {
            if (matches[i] < 0)
                continue;
            if (char.IsHighSurrogate(updated[i])
                && (i + 1 >= matches.Length || matches[i + 1] != matches[i] + 1))
                matches[i] = -1;
            else if (char.IsLowSurrogate(updated[i])
                && (i == 0 || matches[i - 1] != matches[i] - 1))
                matches[i] = -1;
        }
        return matches;
    }
}
