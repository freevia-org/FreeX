using Avalonia;
using FluentAssertions;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class RubyFormattingTests
{
    [Fact]
    public async Task Partial_base_formatting_preserves_the_guide_and_survives_another_edit()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 10 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字語", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじご", RunFormatting.Default));
            var paragraph = new Paragraph("A");
            paragraph.Runs.Add(Run.FromRuby(ruby));
            paragraph.Runs.Add(new Run("Z"));
            var doc = new TextDocument();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SetSelectionRangePublic(0, 1, 0, 2);
            view.ToggleBold();
            view.MoveCaretToBlock(0, 0);
            view.InsertText("X");

            var updated = (Paragraph)view.Document.Blocks[0];
            var annotation = updated.Runs.Single(run => run.Ruby is not null).Ruby!;
            annotation.BaseText.Should().Be("漢字語");
            annotation.PhoneticFragments.Select(fragment => fragment.Text).Should().Equal("かんじご");
            annotation.BaseFragments.Should().Contain(fragment => fragment.Text == "漢" && fragment.Formatting.Bold);
            annotation.BaseFragments.Should().Contain(fragment => fragment.Text == "字語" && !fragment.Formatting.Bold);
        });
        Assert.True(ran);
    }
}
