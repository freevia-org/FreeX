using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static XElement? BuildParagraphSpacing(ParagraphFormatting formatting)
    {
        var spacing = new XElement(W + "spacing");
        AddAxis(before: true); AddAxis(before: false);
        if (ShouldWriteLineSpacing(formatting))
        {
            var (line, rule) = formatting.LineRule switch
            {
                LineSpacingRule.Exact => ((int)Math.Round(formatting.LineHeightPt * 20), "exact"),
                LineSpacingRule.AtLeast => ((int)Math.Round(formatting.LineHeightPt * 20), "atLeast"),
                _ => ((int)Math.Round(formatting.LineSpacing * 240), "auto")
            };
            spacing.Add(new XAttribute(W + "line", line), new XAttribute(W + "lineRule", rule));
        }
        return spacing.HasAttributes ? spacing : null;

        void AddAxis(bool before)
        {
            var name = before ? "before" : "after";
            var value = before ? formatting.SpaceBeforePt : formatting.SpaceAfterPt;
            var automatic = before ? formatting.BeforeAutoSpacing : formatting.AfterAutoSpacing;
            var authored = before ? formatting.SpaceBeforeIsSet : formatting.SpaceAfterIsSet;
            var source = formatting.InheritedParagraphSpacing;
            var matches = before ? source.MatchesBefore(formatting) : source.MatchesAfter(formatting);
            var numericWasAuthored = before ? source.BeforeNumericWasAuthored : source.AfterNumericWasAuthored;
            var automaticWasAuthored = before ? source.BeforeAutomaticWasAuthored : source.AfterAutomaticWasAuthored;
            var wasAutomatic = before ? source.BeforeWasAutomatic : source.AfterWasAutomatic;
            // A matching unflagged imported axis remains inherited, even when its raw number is positive.
            if (!authored && source.HasValue && matches) return;
            if (automatic)
            {
                // Retain the established canonical automatic representation, without a competing number.
                spacing.Add(new XAttribute(W + (name + "Autospacing"), "1"));
                return;
            }
            if (!authored && !source.HasValue && value <= 0) return; // Native legacy positive setters.
            if (automaticWasAuthored || source.HasValue && wasAutomatic)
                spacing.Add(new XAttribute(W + (name + "Autospacing"), "0"));
            // An unchanged source automatic-off token alone must not invent a numeric declaration.
            if (source.HasValue && matches && automaticWasAuthored && !numericWasAuthored) return;
            spacing.Add(new XAttribute(W + name, PointsToDxa(value)));
        }
    }
}
