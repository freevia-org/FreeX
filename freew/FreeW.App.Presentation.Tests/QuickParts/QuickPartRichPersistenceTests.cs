using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartRichPersistenceTests
{
    [Fact]
    public void FreshLibraryRestoresRichValuesResourcesAndOriginalSpacingTuples()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var (document, content, original) = Source();
        var captured = content.ExportData();
        var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySaveEntry(QuickPart.FromRichContent("Block", content, "AutoText", "Letters", "Description")).Should().BeTrue();
        document.EmbeddedFonts[0].Regular![0] = 99;
        ((Paragraph)document.Blocks[0]).Runs[0].Text = "changed source";
        var entry = QuickPartLibrary.LoadFromPath(path).GetEntry(new("Block", "AutoText", "Letters"));
        entry!.Availability.Should().Be(QuickPartEntryAvailability.RichFragment);
        entry.Part!.Text.Should().Be("abCD\nef\ng"); entry.Part.Description.Should().Be("Description");
        var restored = entry.Part.RichContent!.ExportData();
        JsonSerializer.Serialize(restored).Should().Be(JsonSerializer.Serialize(captured));
        var paragraph = restored.Paragraphs[0];
        paragraph.Runs.Select(r => r.Text).Should().Equal("ab", "CD");
        paragraph.Runs[0].StyleId.Should().Be("Emphasis"); paragraph.StyleId.Should().Be("Body");
        paragraph.Runs[0].Formatting.ExplicitlyOff.Should().Be(RunToggleOverrides.Italic);
        paragraph.Runs[0].Formatting.ThemeColor!.ThemeToken.Should().Be("accent1");
        paragraph.Formatting.InheritedLineSpacing.ExportState().Should().Be(captured.Paragraphs[0].Formatting.InheritedLineSpacing.ExportState());
        paragraph.Formatting.InheritedLineSpacing.Matches(original).Should().BeTrue();
        paragraph.Formatting.InheritedLineSpacing.Matches(paragraph.Formatting).Should().BeFalse();
        paragraph.Formatting.InheritedParagraphSpacing.ExportState().Should().Be(captured.Paragraphs[0].Formatting.InheritedParagraphSpacing.ExportState());
        paragraph.Formatting.InheritedParagraphSpacing.MatchesAfter(original).Should().BeTrue();
        paragraph.Formatting.InheritedParagraphSpacing.MatchesAfter(paragraph.Formatting).Should().BeFalse();
        restored.Paragraphs[0].SelectedMark!.Formatting!.FontSizePt.Should().Be(24);
        restored.Paragraphs[1].SelectedMark.Should().NotBeNull(); restored.Paragraphs[1].SelectedMark!.Formatting.Should().BeNull();
        restored.Paragraphs[2].SelectedMark.Should().BeNull();
        restored.Context.EmbeddedFonts[0].Regular.Should().Equal((byte)1, (byte)2, (byte)3);
        restored.Context.Theme.NativeResources.Single(p => p.PartName.EndsWith("image1.bin")).Bytes.Should().Equal((byte)4, (byte)5);
        restored.Context.ContentTypeDefaults["bin"].Should().Be("application/octet-stream");
        var materialized = entry.Part.RichContent.Materialize();
        materialized.Document.Blocks.Cast<Paragraph>().Select(p => p.PlainText).Should().Equal("abCD", "ef", "g");
        materialized.Document.Styles["Emphasis"].Run.Underline.Should().BeTrue();
        ((Paragraph)materialized.Document.Blocks[0]).Runs[0].Text = "local copy";
        ((Paragraph)entry.Part.RichContent.Materialize().Document.Blocks[0]).PlainText.Should().Be("abCD");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        json.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        json.RootElement[0].GetProperty("RichContent").GetProperty("Data").GetProperty("Version").GetInt32().Should().Be(1);
        File.ReadAllText(path).Should().NotContain("$type").And.NotContain("$ref");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("kind")]
    [InlineData("version")]
    [InlineData("invalid")]
    [InlineData("case")]
    public void PresentUnavailableRichEntryStaysDisabledAndSurvivesUnrelatedWrites(string role)
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        library.Save(new QuickPart("Plain", ["legacy"]));
        library.TrySaveEntry(QuickPart.FromRichContent("Valid", Source().Content)).Should().BeTrue();
        var array = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        var disabled = array[1]!.DeepClone().AsObject(); disabled["Name"] = "Disabled";
        if (role == "null") disabled["RichContent"] = null;
        if (role == "kind") disabled["RichContent"]!["Kind"] = "FutureKind";
        if (role == "version") disabled["RichContent"]!["Data"]!["Version"] = 999;
        if (role == "invalid") disabled["RichContent"]!["Data"]!["Context"] = null;
        if (role == "case") { var value = disabled["RichContent"]; disabled.Remove("RichContent"); disabled["richContent"] = value; }
        disabled["FutureEntryField"] = new JsonArray(7, "preserve me"); array.Add(disabled);
        var before = disabled.DeepClone(); File.WriteAllText(path, array.ToJsonString());
        library = QuickPartLibrary.LoadFromPath(path);
        library.Get("Plain")!.Text.Should().Be("legacy"); library.Get("Valid")!.RichContent.Should().NotBeNull();
        library.Get("Disabled").Should().BeNull();
        var unavailable = library.Entries.Single(e => e.Identity?.Name == "Disabled");
        unavailable.CanInsert.Should().BeFalse(); unavailable.Part.Should().BeNull();
        var picker = new QuickPartInsertSession(library, supportsRichContent: true);
        picker.SelectIndex(picker.Current.Names.ToList().IndexOf("Disabled")).CanInsert.Should().BeFalse();
        picker.AcceptSelection().Should().BeNull();
        library.TrySaveEntry(new QuickPart("Later", ["new"])).Should().BeTrue();
        library.TryRemove("Plain").Should().BeTrue();
        var after = JsonNode.Parse(File.ReadAllText(path))!.AsArray().Single(n => n?["Name"]?.GetValue<string>() == "Disabled");
        JsonNode.DeepEquals(before, after).Should().BeTrue();
        library.Get("Valid")!.RichContent.Should().NotBeNull();
    }

    [Fact]
    public void CompositeIdentityIsAdditiveAndLegacyAmbiguityCannotOverwriteOrDelete()
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        var content = Source().Content;
        library.TrySaveEntry(QuickPart.FromRichContent("Same", content, "AutoText", "First")).Should().BeTrue();
        library.TrySaveEntry(new QuickPart("same", ["second"], "AutoText", "Second", null)).Should().BeTrue();
        library.Get("SAME").Should().BeNull();
        library.TrySave(new QuickPart("same", ["must not overwrite"])).Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace(); library.TryRemove("same").Should().BeFalse();
        library.Entries.Should().HaveCount(2);
        library.GetEntry(new(" same ", " autotext ", " first "))!.Part!.RichContent.Should().NotBeNull();
        library.TryRemoveEntry(new("same", "AutoText", "Second")).Should().BeTrue();
        library.Get("same")!.RichContent.Should().NotBeNull();
        // Existing unique-name API still overwrites metadata as well as plain content.
        library.TrySave(new QuickPart("same", ["legacy replacement"], "Quick Parts", "General", null)).Should().BeTrue();
        library.Entries.Should().ContainSingle(); library.Get("same")!.RichContent.Should().BeNull();
    }

    [Fact]
    public void OpaqueSameNameRequiresExplicitExactDeleteAndNeverBecomesPlain()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string raw = "[{\"Name\":\"Opaque\",\"Lines\":[\"preview is not authority\"],\"Gallery\":\"AutoText\",\"Category\":\"Letters\",\"Description\":\"\",\"RichContent\":null}]";
        File.WriteAllText(path, raw); var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySave(new QuickPart("Opaque", ["wrong"])).Should().BeFalse();
        library.TryRemove("Opaque").Should().BeFalse();
        library.TrySaveEntry(new QuickPart("Opaque", ["wrong"], "AutoText", "Letters", null)).Should().BeFalse();
        File.ReadAllText(path).Should().Be(raw);
        var organizer = new BuildingBlocksOrganizerSession(library);
        organizer.Current.CanInsert.Should().BeFalse(); organizer.Current.CanDelete.Should().BeTrue();
        organizer.AcceptSelection().Should().BeNull();
        organizer.DeleteSelection().Items.Should().BeEmpty();
        QuickPartLibrary.LoadFromPath(path).Entries.Should().BeEmpty();
    }

    [Fact]
    public void AcceptedActionsOwnFrozenContentButChangedOrDeletedPickerEntriesRefuseAcceptance()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySaveEntry(QuickPart.FromRichContent("Block", Source().Content)).Should().BeTrue();
        var picker = new QuickPartInsertSession(library, supportsRichContent: true);
        var organizer = new BuildingBlocksOrganizerSession(library, supportsRichContent: true);
        var accepted = picker.AcceptSelection(); var acceptedOrganizer = organizer.AcceptSelection();
        accepted!.RichContent.Should().NotBeNull(); acceptedOrganizer!.RichContent.Should().NotBeNull();
        var writer = QuickPartLibrary.LoadFromPath(path); writer.TrySaveEntry(new QuickPart("Block", ["replacement"])).Should().BeTrue();
        picker.AcceptSelection().Should().BeNull(); organizer.AcceptSelection().Should().BeNull();
        organizer.DeleteSelection(); library.LastError.Should().NotBeNullOrWhiteSpace();
        QuickPartLibrary.LoadFromPath(path).Get("Block")!.Text.Should().Be("replacement");
        accepted.RichContent!.Materialize().Document.Blocks.Cast<Paragraph>().First().PlainText.Should().Be("abCD");
        acceptedOrganizer.RichContent!.Materialize().Document.Blocks.Cast<Paragraph>().First().PlainText.Should().Be("abCD");
        var freshPicker = new QuickPartInsertSession(library); writer.TryRemoveEntry(new("Block")).Should().BeTrue();
        freshPicker.AcceptSelection().Should().BeNull();
    }

    [Fact]
    public void LegacyFiveFieldArrayAndMalformedNeighborRemainIndependent()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string legacy = "[{\"Name\":\"Plain\",\"Lines\":[\"a\",\"b\"],\"Gallery\":\"AutoText\",\"Category\":\"Letters\",\"Description\":\"old\"},{\"Name\":4,\"Future\":true}]";
        File.WriteAllText(path, legacy); var library = QuickPartLibrary.LoadFromPath(path);
        library.Get("plain")!.ContentKind.Should().Be(QuickPartContentKind.PlainText);
        library.Get("plain")!.Lines.Should().Equal("a", "b");
        library.TrySave(new QuickPart("Other", ["new"])).Should().BeTrue();
        var array = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        array.Single(n => n?["Name"]?.ToJsonString() == "4")!["Future"]!.GetValue<bool>().Should().BeTrue();
        array.Single(n => n?["Name"]?.ToJsonString() == "\"Plain\"")!.AsObject().ContainsKey("RichContent").Should().BeFalse();
    }

    [Fact]
    public void ValidUnknownRootIsReadOnlyRatherThanQuarantinedOrOverwritten()
    {
        using var temporary = new TestTemporaryDirectory("freew-quickparts-rich-");
        var path = Path.Combine(temporary.Path, "quickparts.json");
        const string future = "{\"Version\":99,\"Entries\":[{\"Name\":\"Future\",\"Content\":\"retain exactly\"}]}";
        File.WriteAllText(path, future); var before = File.ReadAllBytes(path);
        var library = QuickPartLibrary.LoadFromPath(path);
        library.LastError.Should().NotBeNullOrWhiteSpace();
        library.TrySave(new QuickPart("Other", ["not accepted"])).Should().BeFalse();
        library.TryRemove("Future").Should().BeFalse();
        library.TrySaveEntry(QuickPart.FromRichContent("Rich", Source().Content)).Should().BeFalse();
        library.TryRemoveEntry(new("Future")).Should().BeFalse();
        library.LastError.Should().NotBeNullOrWhiteSpace(); library.Entries.Should().BeEmpty();
        File.ReadAllBytes(path).Should().Equal(before); File.Exists(path + ".unreadable").Should().BeFalse();
        // A later externally supplied supported root is reclassified; the refusal is not sticky.
        File.WriteAllText(path, "[]");
        library.TrySave(new QuickPart("Accepted", ["supported root"])).Should().BeTrue();
        library.LastError.Should().BeNull();
        QuickPartLibrary.LoadFromPath(path).Get("Accepted")!.Text.Should().Be("supported root");
    }

    [Fact]
    public void NamingCapturedContentDoesNotRecaptureTheChangedSourceOrTurnPlainFactoriesRich()
    {
        var (document, captured, _) = Source();
        ((Paragraph)document.Blocks[0]).Runs[0].Text = "changed after capture";
        var part = QuickPartCommandPlanner.CreateRichSelection(captured, " Frozen ");
        part!.Text.Should().Be("abCD\nef\ng"); part.RichContent.Should().BeSameAs(captured);
        QuickPartCommandPlanner.CreateRichSelection(captured, " ").Should().BeNull();
        QuickPartCommandPlanner.CreateSelection("abCD", "plain")!.ContentKind.Should().Be(QuickPartContentKind.PlainText);
    }

    [Fact]
    public void ExistingConsumersAcceptPlainButMustOptInBeforeReceivingRichActions()
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        library.TrySaveEntry(new QuickPart("Alpha", ["plain"])).Should().BeTrue();
        library.TrySaveEntry(QuickPart.FromRichContent("Zulu", Source().Content)).Should().BeTrue();
        var oldPicker = new QuickPartInsertSession(library);
        oldPicker.AcceptSelection().Should().Be(new QuickPartInsertAction("Alpha", "plain"));
        oldPicker.SelectIndex(1).CanInsert.Should().BeFalse(); oldPicker.AcceptSelection().Should().BeNull();
        var oldOrganizer = BuildingBlocksOrganizerPlanner.CreateSession(library);
        oldOrganizer.AcceptSelection().Should().Be(new BuildingBlocksOrganizerAction(BuildingBlocksOrganizerActionKind.Insert, "Alpha", "plain"));
        oldOrganizer.SelectIndex(1).CanInsert.Should().BeFalse(); oldOrganizer.AcceptSelection().Should().BeNull();
        var capablePicker = new QuickPartInsertSession(library, supportsRichContent: true);
        capablePicker.SelectIndex(1).CanInsert.Should().BeTrue(); capablePicker.AcceptSelection()!.RichContent.Should().NotBeNull();
        var capableOrganizer = BuildingBlocksOrganizerPlanner.CreateSession(library, supportsRichContent: true);
        capableOrganizer.SelectIndex(1).CanInsert.Should().BeTrue(); capableOrganizer.AcceptSelection()!.RichContent.Should().NotBeNull();
    }

    [Fact]
    public void SelectingTheDisplayedSnapshotCannotBorrowAChangedOrNewLibraryEntry()
    {
        var library = QuickPartLibrary.LoadFromPath(null);
        library.Save(new QuickPart("Bravo", ["original first"])); library.Save(new QuickPart("Delta", ["original second"]));
        var picker = new QuickPartInsertSession(library);
        var displayed = picker.Current.Names;
        displayed.Should().Equal("Bravo", "Delta");
        library.Save(new QuickPart("Alpha", ["new sorted prefix"]));
        library.Save(new QuickPart("Bravo", ["redefined first"]));
        picker.SelectIndex(0).Names.Should().BeSameAs(displayed);
        picker.Current.Names.Should().Equal("Bravo", "Delta"); picker.AcceptSelection().Should().BeNull();
        picker.SelectIndex(1);
        picker.AcceptSelection().Should().Be(new QuickPartInsertAction("Delta", "original second"));
        library.Remove("Delta"); picker.SelectIndex(1).Names.Should().Equal("Bravo", "Delta");
        picker.AcceptSelection().Should().BeNull();
    }

    private static (TextDocument Document, QuickPartRichContent Content, ParagraphFormatting Original) Source()
    {
        var document = new TextDocument(); document.Styles.Clear();
        document.Styles.Add("Body", new() { Id = "Body", Name = "Body", Type = StyleType.Paragraph });
        document.Styles.Add("Emphasis", new() { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character,
            Run = new() { Underline = true } });
        document.DefaultRun = new() { FontFamily = "FixtureFace", FontSizePt = 13, LanguageTag = "en-GB" };
        document.EmbeddedFonts.Add(new("FixtureFace", Regular: [1, 2, 3]));
        document.Preserved.ContentTypeDefaults.Add("bin", "application/octet-stream");
        document.Theme = document.Theme with { NativeThemeXml = "<theme/>", NativeThemePartName = "/word/theme/theme1.xml",
            NativeResources = [new(new PreservedPart("/word/theme/_rels/theme1.xml.rels", Encoding.UTF8.GetBytes(
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rImage\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image1.bin\"/></Relationships>"))),
                new(new PreservedPart("/word/media/image1.bin", [4, 5], "application/octet-stream"))] };
        document.Preserved.DocumentDefaults = new(XElement.Parse("<defaults/>"), XElement.Parse("<run/>"), XElement.Parse("<paragraph/>"));
        var original = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 23.5,
            SpaceAfterPt = 9, SpaceAfterIsSet = true };
        var first = new Paragraph { StyleId = "Body", MarkFormatting = new() { FontSizePt = 24 },
            Formatting = original with { LineHeightPt = 31, SpaceAfterPt = 3,
                InheritedLineSpacing = InheritedLineSpacingSource.Capture(original),
                InheritedParagraphSpacing = InheritedParagraphSpacingSource.Capture(original, afterNumeric: true),
                TabStops = [new(32, TabStopAlignment.Decimal, TabLeader.Dots)] } };
        first.Runs.AddRange([new("ab", new() { Bold = true, ExplicitlyOff = RunToggleOverrides.Italic,
            ThemeColor = new("accent1", "123456"), CharacterSpacingExplicitZero = true }) { StyleId = "Emphasis" }, new("CD")]);
        var second = new Paragraph("ef"); var third = new Paragraph("g"); document.Blocks.AddRange([first, second, third]);
        var capture = QuickPartRichCapture.Capture(document, [new(first, 0, 4, true), new(second, 0, 2, true), new(third, 0, 1, false)]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        return (document, capture.Content!, original);
    }
}
