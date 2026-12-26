namespace FreeP.Core.Model;

public static class SlideCommentMentionEdits
{
    public static string LegacyAuthorId(string name, string initials)
    {
        var bytes = System.Security.Cryptography.MD5.HashData(
            System.Text.Encoding.UTF8.GetBytes($"freep-modern-comment-author|{name}|{initials}"));
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x30);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return $"{{{new Guid(bytes):D}}}";
    }

    // Treat a text replacement as one contiguous edit. A touched mention becomes
    // plain text; identities outside the edit move with their original text.
    public static IReadOnlyList<SlideCommentMention> Rebase(
        string before, string after, IEnumerable<SlideCommentMention> mentions)
    {
        int start = 0;
        while (start < before.Length && start < after.Length && before[start] == after[start])
            start++;
        if (start > 0 && start < before.Length && char.IsLowSurrogate(before[start]))
            start--;
        int oldEnd = before.Length, newEnd = after.Length;
        while (oldEnd > start && newEnd > start && before[oldEnd - 1] == after[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }
        if (oldEnd < before.Length && oldEnd > start && char.IsLowSurrogate(before[oldEnd]))
        {
            oldEnd++;
            newEnd++;
        }
        int delta = newEnd - oldEnd;
        // A whole-field replacement can have several equally valid edit locations
        // (for example deleting one of two identical mentions). Keep an identity
        // only if both left- and right-biased interpretations agree.
        int rightOld = before.Length, rightNew = after.Length;
        while (rightOld > 0 && rightNew > 0 && before[rightOld - 1] == after[rightNew - 1])
        {
            rightOld--;
            rightNew--;
        }
        int rightStart = 0;
        while (rightStart < rightOld && rightStart < rightNew && before[rightStart] == after[rightStart])
            rightStart++;
        if (rightStart > 0 && rightStart < before.Length && char.IsLowSurrogate(before[rightStart]))
            rightStart--;
        if (rightOld < before.Length && rightOld > rightStart && char.IsLowSurrogate(before[rightOld]))
        {
            rightOld++;
            rightNew++;
        }
        int rightDelta = rightNew - rightOld;
        var result = new List<SlideCommentMention>();
        foreach (var mention in mentions)
        {
            if (!IsValid(before, mention))
                continue;
            int end = mention.Start + mention.Length;
            int? leftPosition = end <= start ? mention.Start :
                mention.Start >= oldEnd ? mention.Start + delta : null;
            int? rightPosition = end <= rightStart ? mention.Start :
                mention.Start >= rightOld ? mention.Start + rightDelta : null;
            if (leftPosition is int position && leftPosition == rightPosition)
                result.Add(mention with { Start = position });
        }
        return result;
    }

    public static bool IsValid(string text, SlideCommentMention mention) =>
        !string.IsNullOrWhiteSpace(mention.AuthorId) && mention.Start >= 0 &&
        mention.Length > 1 && mention.Start <= text.Length - mention.Length &&
        text[mention.Start] == '@' &&
        (mention.Start == 0 || !char.IsLowSurrogate(text[mention.Start])) &&
        (mention.Start + mention.Length == text.Length || !char.IsLowSurrogate(text[mention.Start + mention.Length]));
}
