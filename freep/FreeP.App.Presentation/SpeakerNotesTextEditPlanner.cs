using FreeP.Core.Model;

namespace FreeP.App.Compositor;

// The notes pane is a plain-text control. Match its old and new text before rebuilding
// the body so authored runs stay attached to their text rather than to character offsets.
internal static class SpeakerNotesTextEditPlanner
{
    private sealed record RunSpan(Run Run, int Start, int Length, bool TrimLeadingLf = false);
    internal readonly record struct Change(int Start, int Removed, int Inserted);

    internal static string Normalize(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    // The caret after a native edit disambiguates deletion of identical adjacent text.
    // Reject the hint if the unchanged suffix does not agree with the previous text.
    internal static Change? DescribeChange(string before, string after, int caret)
    {
        before = Normalize(before);
        caret = Math.Clamp(caret, 0, after.Length);
        if (SplitsCrLf(after, caret))
            return null;
        caret = Normalize(after[..caret]).Length;
        after = Normalize(after);
        var suffix = after.Length - caret;
        if (suffix > before.Length || !before.AsSpan(before.Length - suffix).SequenceEqual(after.AsSpan(caret)))
            return null;
        var prefix = 0;
        var limit = Math.Min(caret, before.Length - suffix);
        while (prefix < limit && before[prefix] == after[prefix])
            prefix++;
        return new Change(prefix, before.Length - suffix - prefix, caret - prefix);
    }

    internal static Change? DescribeNativeChange(string before, string after, int offset, int removed, int added)
    {
        if (offset < 0 || removed < 0 || added < 0
            || offset > before.Length - removed || offset > after.Length - added)
            return null;
        if (SplitsCrLf(before, offset) || SplitsCrLf(before, offset + removed)
            || SplitsCrLf(after, offset) || SplitsCrLf(after, offset + added))
        {
            // Native controls may report offsets in their LF-normalized projection.
            var normalizedBefore = Normalize(before);
            var normalizedAfter = Normalize(after);
            if (normalizedBefore == before && normalizedAfter == after)
                return null;
            return DescribeNativeChange(normalizedBefore, normalizedAfter, offset, removed, added);
        }
        var prefix = Normalize(before[..offset]);
        var removedText = Normalize(before.Substring(offset, removed));
        var insertedText = Normalize(after.Substring(offset, added));
        if (prefix != Normalize(after[..offset])
            || Normalize(before[(offset + removed)..]) != Normalize(after[(offset + added)..]))
            return null;
        return new Change(prefix.Length, removedText.Length, insertedText.Length);
    }

    internal static Change? DescribeSelectionChange(string before, string after, int start, int end)
    {
        if (start < 0 || end < start || end > before.Length
            || SplitsCrLf(before, start) || SplitsCrLf(before, end))
            return null;
        var prefix = Normalize(before[..start]);
        var suffix = Normalize(before[end..]);
        after = Normalize(after);
        if (!after.StartsWith(prefix, StringComparison.Ordinal)
            || !after.EndsWith(suffix, StringComparison.Ordinal)
            || after.Length < prefix.Length + suffix.Length)
            return null;
        return new Change(prefix.Length, Normalize(before.Substring(start, end - start)).Length,
            after.Length - prefix.Length - suffix.Length);
    }

    private static bool SplitsCrLf(string text, int offset) =>
        offset > 0 && offset < text.Length && text[offset - 1] == '\r' && text[offset] == '\n';

    internal static string PlainText(TextBody? body) => body is null ? string.Empty
        : string.Join("\n", body.Paragraphs.Select(p => Normalize(string.Concat(p.Runs.Select(r => r.Text)))));

    private static string NormalizeRun(string text, ref bool previousCr, out bool trimLeadingLf)
    {
        trimLeadingLf = previousCr && text.Length > 0 && text[0] == '\n';
        if (text.Length > 0)
            previousCr = text[^1] == '\r';
        return Normalize(trimLeadingLf ? text[1..] : text);
    }

    // Keep source identities outside the native edit. Newly inserted text can recover
    // deleted source characters only between its surviving neighbors.
    internal static int[]? ComposeMapping(TextBody? originalBody, string before, string after, int[]? previous, Change? change)
    {
        var original = PlainText(originalBody);
        before = Normalize(before);
        after = Normalize(after);
        if (change is null)
        {
            var prefix = 0;
            while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix])
                prefix++;
            var suffix = 0;
            while (suffix < before.Length - prefix && suffix < after.Length - prefix
                && before[before.Length - suffix - 1] == after[after.Length - suffix - 1])
                suffix++;
            change = new Change(prefix, before.Length - prefix - suffix, after.Length - prefix - suffix);
        }
        if (change is not { } edit || edit.Start < 0 || edit.Removed < 0 || edit.Inserted < 0
            || edit.Start > before.Length - edit.Removed || edit.Start > after.Length - edit.Inserted)
            return null;
        previous ??= original == before
            ? Enumerable.Range(0, original.Length).ToArray()
            : MatchRich(original, before, RichSpans(originalBody), 0);
        var oldEnd = edit.Start + edit.Removed;
        var newEnd = edit.Start + edit.Inserted;
        if (previous.Length != before.Length
            || !before.AsSpan(0, edit.Start).SequenceEqual(after.AsSpan(0, edit.Start))
            || !before.AsSpan(oldEnd).SequenceEqual(after.AsSpan(newEnd)))
            return null;

        var result = new int[after.Length];
        Array.Fill(result, -1);
        Array.Copy(previous, 0, result, 0, edit.Start);
        Array.Copy(previous, oldEnd, result, newEnd, before.Length - oldEnd);
        var left = edit.Start - 1;
        while (left >= 0 && previous[left] < 0)
            left--;
        var right = oldEnd;
        while (right < previous.Length && previous[right] < 0)
            right++;
        var sourceStart = left < 0 ? 0 : previous[left] + 1;
        var sourceEnd = right == previous.Length ? original.Length : previous[right];
        if (sourceEnd < sourceStart || edit.Inserted == 0)
            return result;
        var richSpans = RichSpans(originalBody);
        var recovered = MatchRich(original.Substring(sourceStart, sourceEnd - sourceStart),
            after.Substring(edit.Start, edit.Inserted), richSpans, sourceStart);
        // A replacement may coincidentally share letters with a deleted link. Only
        // recover a rich run when its entire text survived contiguously.
        foreach (var span in richSpans)
        {
            var start = span.Start - sourceStart;
            if (start < 0 || start > sourceEnd - sourceStart - span.Length)
                continue;
            var target = Array.IndexOf(recovered, start);
            var whole = target >= 0 && target <= recovered.Length - span.Length;
            for (var i = 0; whole && i < span.Length; i++)
                whole = recovered[target + i] == start + i;
            if (!whole)
                for (var i = 0; i < recovered.Length; i++)
                    if (recovered[i] >= start && recovered[i] < start + span.Length)
                        recovered[i] = -1;
        }
        for (var i = 0; i < recovered.Length; i++)
            if (recovered[i] >= 0)
                result[edit.Start + i] = sourceStart + recovered[i];
        return result;
    }

    internal static TextBody? Build(string? text, TextBody? existing, int[]? mapping = null)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var updated = Normalize(text);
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
            var previousCr = false;
            foreach (var run in paragraph.Runs)
            {
                var normalizedRun = NormalizeRun(run.Text, ref previousCr, out var trimLeadingLf);
                if (normalizedRun.Length > 0)
                    spans.Add(new RunSpan(run, original.Length, normalizedRun.Length, trimLeadingLf));
                else if (run.Text.Length == 0 && HasPayload(run))
                    emptyRichRuns.Add((run, original.Length));
                original.Append(normalizedRun);
            }
        }

        var oldText = original.ToString();
        if (mapping is null && string.Equals(oldText, updated, StringComparison.Ordinal))
            return TextBodyModelCloner.CloneTextBody(existing);

        var matches = mapping is not null && mapping.Length == updated.Length
            ? mapping : MatchRich(oldText, updated, spans, 0);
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
            // Newlines inside an authored run belong to that run, including atomic payloads.
            while (lineEnd >= 0 && matches[lineEnd] >= 0
                && sourceAt[matches[lineEnd]] is not null)
                lineEnd = updated.IndexOf('\n', lineEnd + 1);
            if (lineEnd < 0)
                lineEnd = updated.Length;

            var oldAnchor = -1;
            for (var i = lineStart; i < lineEnd && oldAnchor < 0; i++)
                oldAnchor = matches[i];
            if (oldAnchor < 0)
                for (var i = lineEnd + 1; i < updated.Length; i++)
                    if (matches[i] >= 0 && sourceAt[matches[i]] is not null)
                    {
                        oldAnchor = matches[i];
                        break;
                    }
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
                    rich.Text = whole && !span.TrimLeadingLf ? span.Run.Text : value;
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

    private static List<RunSpan> RichSpans(TextBody? body)
    {
        var spans = new List<RunSpan>();
        if (body is null)
            return spans;
        var offset = 0;
        for (var i = 0; i < body.Paragraphs.Count; i++)
        {
            if (i > 0)
                offset++;
            var previousCr = false;
            foreach (var run in body.Paragraphs[i].Runs)
            {
                var length = NormalizeRun(run.Text, ref previousCr, out _).Length;
                if (length > 0 && HasPayload(run))
                    spans.Add(new RunSpan(run, offset, length));
                offset += length;
            }
        }
        return spans;
    }

    private static int[] MatchRich(string original, string updated, IReadOnlyList<RunSpan> spans, int offset)
    {
        if (string.Equals(original, updated, StringComparison.Ordinal))
            return MatchUnbounded(original, updated);

        var result = new int[updated.Length];
        Array.Fill(result, -1);
        var oldPos = 0;
        var newPos = 0;
        void MatchGap(int oldEnd, int newEnd)
        {
            var gap = MatchUnbounded(original.Substring(oldPos, oldEnd - oldPos),
                updated.Substring(newPos, newEnd - newPos));
            for (var i = 0; i < gap.Length; i++)
                if (gap[i] >= 0)
                    result[newPos + i] = oldPos + gap[i];
        }

        // Unique whole rich runs are reliable anchors even when a large paste exceeds
        // the bounded character-diff budget. Ambiguous or reordered runs are not guessed.
        foreach (var span in spans)
        {
            if (!HasPayload(span.Run))
                continue;
            var start = span.Start - offset;
            if (start < oldPos || span.Length > original.Length - start)
                continue;
            var value = original.Substring(start, span.Length);
            if (original.IndexOf(value, StringComparison.Ordinal) != start
                || original.LastIndexOf(value, StringComparison.Ordinal) != start)
                continue;
            var target = updated.IndexOf(value, newPos, StringComparison.Ordinal);
            if (target < newPos || updated.LastIndexOf(value, StringComparison.Ordinal) != target)
                continue;
            MatchGap(start, target);
            for (var i = 0; i < span.Length; i++)
                result[target + i] = start + i;
            oldPos = start + span.Length;
            newPos = target + span.Length;
        }
        MatchGap(original.Length, updated.Length);
        return result;
    }

    // Match the common edges first (the usual keystroke), then a bounded LCS for
    // replacements with multiple edits. Large replacements retain only the edges.
    private static int[] MatchUnbounded(string original, string updated)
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
