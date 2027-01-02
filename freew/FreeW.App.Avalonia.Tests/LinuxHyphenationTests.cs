using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinuxHyphenationTests
{
    [Theory]
    [InlineData("IĞDIR", "tr_TR", "ığdır")]
    [InlineData("İSTANBUL", "tr-TR", "istanbul")]
    [InlineData("INDIGO", "en_US", "indigo")]
    public void DictionaryCasing_UsesTheSelectedLanguage(string word, string language, string expected)
    {
        Assert.Equal(expected, LinuxHyphenationProvider.LowerForDictionary(word, language));
    }

    [Fact]
    public void DictionaryEncodings_RejectAmbiguousMultibyteFormatsAndUnrepresentableText()
    {
        var latin = LinuxHyphenationProvider.DictionaryEncoding("ISO8859-1");
        Assert.NotNull(latin);
        Assert.True(latin!.IsSingleByte);
        Assert.Equal(new byte[] { 0xe9 }, latin.GetBytes("é"));
        Assert.Throws<System.Text.EncoderFallbackException>(() => latin.GetBytes("Ж"));
        Assert.NotNull(LinuxHyphenationProvider.DictionaryEncoding("UTF-8"));
        Assert.Null(LinuxHyphenationProvider.DictionaryEncoding("UTF-16"));
        Assert.Null(LinuxHyphenationProvider.DictionaryEncoding("not-an-encoding"));
    }

    [Theory]
    [InlineData("Silbentrennung", "de")]
    [InlineData("éléphant", "fr")]
    public void InstalledLanguageDictionaries_ProvideValidSourceOffsets(string word, string language)
    {
        if (!OperatingSystem.IsLinux()) return;
        var offsets = LinuxHyphenationProvider.Default?.BreakPoints(word, language);
        if (offsets is null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FREEW_REQUIRE_SYSTEM_HYPHENATION"));
            return;
        }
        Assert.NotEmpty(offsets);
        Assert.All(offsets, offset => Assert.InRange(offset, 1, word.Length - 1));
    }

    [Fact]
    public async System.Threading.Tasks.Task SystemDictionary_UsesRunLanguageAndRespectsDocumentSettings()
    {
        if (!OperatingSystem.IsLinux()) return;
        var provider = LinuxHyphenationProvider.Default;
        var breaks = provider?.BreakPoints("hyphenation", "en-US");
        if (breaks is null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FREEW_REQUIRE_SYSTEM_HYPHENATION"));
            return;
        }
        Assert.NotEmpty(breaks);
        Assert.All(breaks, offset => Assert.InRange(offset, 1, "hyphenation".Length - 1));
        Assert.Null(provider!.BreakPoints("hyphenation", "zz-ZZ"));

        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Page.AutoHyphenation = true;
            var view = new DocumentView();
            view.LoadDocument(doc);
            Assert.Equal(breaks, view.BuildHostHyphenationOffsets("hyphenation", ParagraphFormatting.Default, _ => "en-US"));
            Assert.Empty(view.BuildHostHyphenationOffsets("hyphenation", ParagraphFormatting.Default, _ => "zz-ZZ"));
            Assert.Empty(view.BuildHostHyphenationOffsets("HYPHENATION",
                ParagraphFormatting.Default with { SuppressAutoHyphens = true }, _ => "en-US"));
            doc.Page.DoNotHyphenateCaps = true;
            Assert.Empty(view.BuildHostHyphenationOffsets("HYPHENATION", ParagraphFormatting.Default, _ => "en-US"));
        });
        Assert.True(ran);
    }

    [Fact]
    public async System.Threading.Tasks.Task ManualReview_UsesInstalledDictionaryAndDoesNotInventUnknownLanguageBreaks()
    {
        if (!OperatingSystem.IsLinux()) return;
        var expected = LinuxHyphenationProvider.Default?.BreakPoints("Silbentrennung", "de-DE");
        if (expected is null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FREEW_REQUIRE_SYSTEM_HYPHENATION"));
            return;
        }
        Assert.NotEmpty(expected);
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = new TextDocument();
            doc.Blocks.Add(new Paragraph { Runs =
            {
                new Run("Silbentrennung", new RunFormatting { LanguageTag = "de-DE" }),
                new Run(" hyphenation", new RunFormatting { LanguageTag = "zz-ZZ" })
            } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var session = view.CreateManualHyphenationSession();
            Assert.Equal("Silbentrennung", session.Current!.Word);
            Assert.Equal(expected, session.Current.Options.Select(option => option.BreakPoint));
            session.Skip();
            Assert.True(session.IsComplete);
        });
        Assert.True(ran);
    }
}
