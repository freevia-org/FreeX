using Avalonia;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class NoteRubyLayoutTests
{
    [Fact]
    public void Footnote_continuation_does_not_split_a_ruby_base()
    {
        var doc = TextDocument.CreateEmpty();
        var note = new Footnote(1, "");
        var paragraph = new Paragraph("Before ");
        var ruby = new RubyAnnotation();
        var baseText = new string('x', 80);
        ruby.BaseFragments.Add(new RubyTextFragment(baseText, RunFormatting.Default));
        ruby.PhoneticFragments.Add(new RubyTextFragment("guide", RunFormatting.Default));
        paragraph.Runs.Add(Run.FromRuby(ruby));
        note.Content.Clear();
        note.Content.Add(paragraph);
        doc.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(
            doc, [1], 1, 10, 20, 20, atomicEquations: true, measureText: (_, text) => text.Length);
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        fragments.Count(fragment => fragment.Text.Contains(baseText, StringComparison.Ordinal)).Should().Be(1);
        fragments.Should().HaveCountGreaterThan(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Note_guides_survive_wrapping_and_export_once(bool endnote)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph
            {
                Runs = { new Run("Body "), endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1) }
            });
            List<Paragraph> content;
            if (endnote)
            {
                doc.Endnotes[1] = new Endnote(1, "");
                content = doc.Endnotes[1].Content;
            }
            else
            {
                doc.Footnotes[1] = new Footnote(1, "");
                content = doc.Footnotes[1].Content;
            }
            content.Clear();
            for (var index = 0; index < 85; index++)
                content.Add(new Paragraph($"Note line {index}"));
            var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 10 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじ", RunFormatting.Default));
            var last = new Paragraph("Before ");
            last.Runs.Add(Run.FromRuby(ruby));
            last.Runs.Add(new Run(" after"));
            content.Add(last);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            var items = view.NoteRenderItems;
            var guide = items.Single(item => item.Text == "かんじ");
            var baseText = items.Single(item => item.Text == "漢字");
            guide.Y.Should().BeLessThan(baseText.Y);
            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Count(op => op.Text == "かんじ").Should().Be(1);
        });
        Assert.True(ran);
    }
}
