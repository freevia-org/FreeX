using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationSpellingDictionaryTests
{
    [Fact]
    public void BundledDictionaries_CheckRegionalSpellingsAndSuggestFromWords()
    {
        var provider = PresentationSpellingProvider.Default;
        provider.Check("color", "en-US").Should().BeTrue();
        provider.Check("colour", "en-GB").Should().BeTrue();
        provider.Check("color", "en-GB").Should().BeFalse();
        provider.Check("colour", "en-US").Should().BeFalse();
        provider.Check("bonjour", "fr-FR").Should().BeNull();
        provider.Check("plannning", null).Should().BeFalse();
        provider.Suggest("plannning", null).Should().Contain("planning");
        provider.Suggest("teh", "en-US").First().Should().Be("the");
        provider.Check("can’t", "en-US").Should().BeTrue();
    }

    [Fact]
    public void Planner_UsesRunLanguageAndNoProofWithOriginalOffsets()
    {
        var body = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.AddRange([
            new Run { Text = "color ", Language = "en-US" },
            new Run { Text = "colour ", Language = "en-GB" },
            new Run { Text = "zzqskip ", NoProof = true },
            new Run { Text = "zzqfr ", Language = "fr-FR" },
            new Run { Text = "plann", Language = "en-US" },
            new Run { Text = "ning", Language = "en-US" }
        ]);
        body.Paragraphs.Add(paragraph);
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape { Id = 4, TextBody = body });

        var plan = PresentationReviewWorkflowPlanner.BuildProofingExecutionPlan(presentation);
        var issue = plan.Issues.Single(i => i.Text == "plannning");
        issue.Start.Should().Be("color colour zzqskip zzqfr ".Length);
        issue.SuggestedReplacement.Should().Be("planning");
        plan.Issues.Should().NotContain(i => i.Text == "color" || i.Text == "colour"
            || i.Text == "zzqskip" || i.Text == "zzqfr");
    }
}
