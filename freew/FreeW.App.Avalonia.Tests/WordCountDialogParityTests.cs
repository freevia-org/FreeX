using Avalonia.Headless;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class WordCountDialogParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task DetailedCount_RecomputesWhenNotesAreToggled()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("One two."));
            document.Footnotes[1] = new Footnote(1, "Three four five.");
            document.Endnotes[2] = new Endnote(2, "Six seven.");

            var dialog = new WordCountDialog(document);
            try
            {
                dialog.Title.Should().Be("Word Count");
                dialog.IncludeNotes.IsChecked.Should().BeFalse();
                dialog.ValueFor("words").Should().Be("2");
                dialog.ValueFor("sentences").Should().Be("1");
                AssertMatchesPlanner(dialog, document, includeNotes: false);

                dialog.IncludeNotes.IsChecked = true;
                dialog.ValueFor("words").Should().Be("7");
                dialog.ValueFor("sentences").Should().Be("3");
                AssertMatchesPlanner(dialog, document, includeNotes: true);

                // Recompute from the document on each change, including after note edits.
                document.Endnotes[2] = new Endnote(2, "Six seven eight nine.");
                dialog.IncludeNotes.IsChecked = false;
                dialog.ValueFor("words").Should().Be("2");
                dialog.IncludeNotes.IsChecked = true;
                dialog.ValueFor("words").Should().Be("9");
                AssertMatchesPlanner(dialog, document, includeNotes: true);
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }

    private static void AssertMatchesPlanner(WordCountDialog dialog, TextDocument document, bool includeNotes)
    {
        var plan = StatisticsDialogPlanner.Build(document, includeNotes, StatisticsDialogDepth.Detailed);
        plan.Rows.Should().HaveCount(9);
        foreach (var row in plan.Rows)
            dialog.ValueFor(row.Key).Should().Be(row.Value);
    }
}
