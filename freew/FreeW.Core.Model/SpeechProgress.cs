namespace FreeW.Core.Model;

/// <summary>A positive range of UTF-16 code units in the exact text supplied to an utterance.</summary>
public readonly record struct SpeechProgressRange(int Start, int Length)
{
    public bool IsValidFor(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Start < 0 || Length <= 0 || Start > text.Length || Length > text.Length - Start)
            return false;
        return !SplitsSurrogate(text, Start) && !SplitsSurrogate(text, Start + Length);
    }

    private static bool SplitsSurrogate(string text, int offset) => offset > 0 && offset < text.Length
        && char.IsHighSurrogate(text[offset - 1]) && char.IsLowSurrogate(text[offset]);
}

/// <summary>
/// Optional per-utterance progress capability. The original speech port remains sufficient for engines
/// without progress. A range describes a unit about to be spoken, not a finished-audio position.
/// </summary>
public interface ISpeechProgressEngine : ISpeechEngine
{
    void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted);
}

/// <summary>
/// Progress in one immutable admitted scope. SegmentIndex is the queue index within Scope, distinct
/// from the original Segment.ParagraphIndex. Scope reference identity survives settings continuation.
/// </summary>
public readonly record struct ReadAloudProgress(
    ReadAloudScope Scope, int SegmentIndex, ReadAloudSegment Segment, SpeechProgressRange Range);
