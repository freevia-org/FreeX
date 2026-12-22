using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationSpellingDictionaryTests
{
    [Fact]
    public void Planner_SuppressesGrammarOverlappingNoProofRuns()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.AddRange([
            new Run { Text = "A ", NoProof = true },
            new Run { Text = "apple. A apple." }
        ]);
        var body = new TextBody();
        body.Paragraphs.Add(paragraph);
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape { Id = 4, TextBody = body });

        var issues = PresentationReviewWorkflowPlanner.BuildProofingExecutionPlan(presentation).Issues
            .Where(i => i.Message == PresentationReviewWorkflowPlanner.ProofingArticleAgreementMessage).ToArray();
        issues.Should().ContainSingle();
        issues[0].Start.Should().BeGreaterThan("A apple.".Length);
    }

    [Fact]
    public void Planner_DefersSuggestionsUntilSelectedAndReusesTheResult()
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Add(new SlideShape { Id = 4, Text = "plannning and plannning" });
        var provider = new CountingProvider();
        var execution = PresentationReviewWorkflowPlanner.BuildProofingExecutionPlan(presentation, spellingProvider: provider);
        provider.Calls.Should().Be(0);

        var pane = PresentationReviewWorkflowPlanner.BuildProofingPanePlan(execution);
        pane.SelectedRow!.SuggestedReplacement.Should().Be("planning");
        provider.Calls.Should().Be(1);
        PresentationReviewWorkflowPlanner.BuildProofingPanePlan(execution);
        provider.Calls.Should().Be(1);

        var second = pane.Rows.Single(r => r.Text == "plannning" && !r.IsSelected);
        PresentationReviewWorkflowPlanner.BuildProofingPanePlan(execution, second.RowIndex);
        provider.Calls.Should().Be(2);
    }

    [Fact]
    public void Provider_CachesNormalizedSuggestionsSeparatelyByLanguage()
    {
        var provider = new PresentationSpellingProvider();
        var first = provider.Suggest("plannning", "en-US");
        provider.Suggest("PLANNning", "en").Should().BeSameAs(first);
        provider.Suggest("plannning", "en-GB").Should().NotBeSameAs(first);
    }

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

    private sealed class CountingProvider : IPresentationSpellingProvider
    {
        public int Calls { get; private set; }
        public bool? Check(string word, string? language) => word != "plannning";
        public IReadOnlyList<string> Suggest(string word, string? language)
        {
            Calls++;
            return ["planning"];
        }
    }
}
