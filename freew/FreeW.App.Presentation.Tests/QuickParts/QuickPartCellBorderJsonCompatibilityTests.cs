using System.Text.Json.Nodes;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartCellBorderJsonCompatibilityTests
{
    [Theory]
    [InlineData(CellBorderAbsence.None, false)]
    [InlineData(CellBorderAbsence.None, true)]
    [InlineData(CellBorderAbsence.Nil, false)]
    [InlineData(CellBorderAbsence.Nil, true)]
    [InlineData(CellBorderAbsence.Unspecified, false)]
    [InlineData(CellBorderAbsence.Unspecified, true)]
    public void TypedAbsenceWinsOverConflictingLegacyAliasesInEitherPropertyOrder(CellBorderAbsence absence, bool aliasesFirst)
    {
        using var temp = new TestTemporaryDirectory("freew-quickpart-border-wire-");
        var path = Path.Combine(temp.Path, "quickparts.json"); Seed(path);
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        var wire = new JsonObject();
        void Aliases() { foreach (var side in Sides) wire.Add("No" + side, absence != CellBorderAbsence.Nil); }
        void Typed() { foreach (var side in Sides) wire.Add(side + "Absence", absence.ToString()); }
        if (aliasesFirst) { Aliases(); Typed(); } else { Typed(); Aliases(); }
        var originalWire = wire.DeepClone();
        Cell(entries)["Borders"] = wire; File.WriteAllText(path, entries.ToJsonString());
        var library = QuickPartLibrary.LoadFromPath(path);
        AssertAbsence(library, absence);
        // Unrelated writes deliberately retain even a known entry's original envelope losslessly.
        library.TrySave(new QuickPart("Other", ["TEXT"])).Should().BeTrue();
        var fresh = QuickPartLibrary.LoadFromPath(path); AssertAbsence(fresh, absence);
        var preserved = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        JsonNode.DeepEquals(originalWire, Cell(preserved)["Borders"]).Should().BeTrue();
        // Explicit replacement has no retained envelope, so its immutable content exercises Write.
        var replacement = QuickPart.FromRichContent("Borders", fresh.Get("Borders")!.RichContent!);
        fresh.TrySaveEntry(replacement).Should().BeTrue();
        AssertAbsence(QuickPartLibrary.LoadFromPath(path), absence);
        var stored = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        var borders = Cell(stored)["Borders"]!.AsObject();
        foreach (var side in Sides)
        {
            borders.ContainsKey("No" + side).Should().BeFalse();
            borders[side + "Absence"]!.GetValue<string>().Should().Be(absence.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BooleanOnlyLegacyAbsenceRetainsBothTrueAndFalseMeanings(bool noBorder)
    {
        using var temp = new TestTemporaryDirectory("freew-quickpart-border-wire-");
        var path = Path.Combine(temp.Path, "quickparts.json"); Seed(path);
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        var wire = new JsonObject(); foreach (var side in Sides) wire.Add("No" + side, noBorder);
        wire.Add("IsEmpty", !noBorder); // Getter emitted by the former default serializer.
        Cell(entries)["Borders"] = wire; File.WriteAllText(path, entries.ToJsonString());
        var library = QuickPartLibrary.LoadFromPath(path);
        var expected = noBorder ? CellBorderAbsence.Nil : CellBorderAbsence.Unspecified;
        AssertAbsence(library, expected);
        library.TrySave(new QuickPart("Other", ["TEXT"])).Should().BeTrue();
        AssertAbsence(QuickPartLibrary.LoadFromPath(path), expected);
    }

    [Theory]
    [InlineData("FutureAbsence")]
    [InlineData("999")]
    public void UnknownAbsenceInKnownVersionStaysDisabledAndOpaqueAcrossUnrelatedWrites(string token)
    {
        using var temp = new TestTemporaryDirectory("freew-quickpart-border-wire-");
        var path = Path.Combine(temp.Path, "quickparts.json"); Seed(path);
        var entries = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        Cell(entries)["Borders"]!["TopAbsence"] = token;
        var before = entries[0]!.DeepClone(); File.WriteAllText(path, entries.ToJsonString());
        var bytes = File.ReadAllBytes(path); var library = QuickPartLibrary.LoadFromPath(path);
        library.Entries.Should().ContainSingle().Which.CanInsert.Should().BeFalse();
        library.Get("Borders").Should().BeNull();
        library.TrySave(new QuickPart("Borders", ["DO NOT FLATTEN"])).Should().BeFalse();
        library.LastError.Should().NotBeNullOrEmpty(); File.ReadAllBytes(path).Should().Equal(bytes);
        library.TrySave(new QuickPart("Other", ["TEXT"])).Should().BeTrue();
        library.TryRemove("Other").Should().BeTrue();
        JsonNode.DeepEquals(before, JsonNode.Parse(File.ReadAllText(path))!.AsArray().Single()).Should().BeTrue();
        QuickPartLibrary.LoadFromPath(path).Entries.Single().CanInsert.Should().BeFalse();
    }

    private static readonly string[] Sides = ["Top", "Left", "Bottom", "Right"];
    private static JsonObject Cell(JsonArray entries) => entries.Single(entry => entry!["Name"]!.GetValue<string>() == "Borders")!
        ["RichContent"]!["Data"]!["Blocks"]![1]!["Table"]!["Rows"]![0]!["Cells"]![0]!.AsObject();
    private static void AssertAbsence(QuickPartLibrary library, CellBorderAbsence expected)
    {
        var entry = library.Get("Borders"); entry.Should().NotBeNull(); entry!.RichContent.Should().NotBeNull();
        var cell = ((Table)entry.RichContent!.Materialize().Document.Blocks[1]).Rows[0].Cells[0];
        cell.PlainText.Should().Be("CELL"); cell.Borders.Should().NotBeNull();
        var borders = cell.Borders!;
        new[] { borders.TopAbsence, borders.LeftAbsence, borders.BottomAbsence, borders.RightAbsence }
            .Should().OnlyContain(value => value == expected);
        new[] { borders.Top, borders.Left, borders.Bottom, borders.Right }.Should().OnlyContain(edge => edge == null);
    }
    private static void Seed(string path)
    {
        var source = TextDocument.CreateEmpty(); source.Blocks.Clear(); source.Styles.Clear();
        source.Blocks.Add(new Paragraph("BEFORE")); var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("CELL"));
        table.Rows[0].Cells[0].Borders = new CellBorders { TopAbsence = CellBorderAbsence.None };
        source.Blocks.Add(table); source.Blocks.Add(new Paragraph("AFTER"));
        var selection = source.Blocks.Select((block, index) => new QuickPartBlockSelection(block,
            block is Paragraph paragraph ? new(paragraph, 0, paragraph.PlainText.Length,
                index < source.Blocks.Count - 1) : null)).ToArray();
        var capture = QuickPartRichCapture.CaptureBlocks(source, selection);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        QuickPartLibrary.LoadFromPath(path).TrySaveEntry(QuickPart.FromRichContent("Borders", capture.Content!)).Should().BeTrue();
    }
}
