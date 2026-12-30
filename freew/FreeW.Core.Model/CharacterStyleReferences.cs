namespace FreeW.Core.Model;

/// <summary>Finds contiguous text carrying a named character style for STYLEREF.</summary>
internal static class CharacterStyleReferences
{
    internal readonly record struct Match(int FirstRun, int LastRun, string Text);

    internal static string? StyleId(TextDocument document, string argument)
    {
        foreach (var style in document.Styles.Values)
            if (style.Type == StyleType.Character
                && (string.Equals(style.Id, argument, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(style.Name, argument, StringComparison.OrdinalIgnoreCase)))
                return style.Id;
        return null;
    }

    internal static IEnumerable<Match> Matches(Paragraph paragraph, string styleId)
    {
        for (var i = 0; i < paragraph.Runs.Count; i++)
        {
            if (!string.Equals(paragraph.Runs[i].StyleId, styleId, StringComparison.OrdinalIgnoreCase))
                continue;
            var first = i;
            var text = new System.Text.StringBuilder();
            do
            {
                text.Append(paragraph.Runs[i].Text);
                i++;
            }
            while (i < paragraph.Runs.Count
                && string.Equals(paragraph.Runs[i].StyleId, styleId, StringComparison.OrdinalIgnoreCase));
            if (text.Length > 0)
                yield return new Match(first, i - 1, text.ToString());
            i--;
        }
    }
}
