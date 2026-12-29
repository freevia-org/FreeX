using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Deleting a picture, shape or text box, saving, undoing and saving again lost the object: the
/// first save became the package objects loaded from the file are kept from, and the object that
/// undo brought back still counted on it. The save now puts back the anchor it dropped, exactly as
/// the file had it (formatting the model has no fields for included), inside its group when the
/// group is still there. A group whose members were all deleted also came back on reopen, because
/// the group's anchor is kept by the group's own name.
/// </summary>
public sealed class DeleteSaveUndoTests
{
    // Excel's group of a rectangle, an oval (or a picture) and a level connector, at D6:F8.
    private static Workbook LoadGroup(bool withPicture) =>
        (Workbook)typeof(ExcelMadeShapeGroupSaveTests)
            .GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [withPicture])!;

    private static (Workbook Workbook, string Drawing) SaveAndReopen(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        string drawing;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            var entry = archive.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
            drawing = entry is null ? "" : new StreamReader(entry.Open()).ReadToEnd();
        }

        saved.Position = 0;
        return (new XlsxFileAdapter().Load(saved), drawing);
    }

    private static string[] Names(Workbook workbook) =>
        [.. workbook.GetSheetAt(0).DrawingShapes.Select(shape => shape.Name!), .. workbook.GetSheetAt(0).Pictures.Select(picture => picture.Name!),
         .. workbook.GetSheetAt(0).TextBoxes.Select(textBox => textBox.Name!)];

    private static List<DeleteDrawingObjectCommand> DeleteEach(Sheet sheet) =>
    [
        .. sheet.DrawingShapes.Select(shape => new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, shape.Id)),
        .. sheet.Pictures.Select(picture => new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Picture, picture.Id)),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingEveryGroupMember_LeavesNoGroup_AndUndoAfterASave_BringsThemAllBack(bool withPicture)
    {
        var workbook = LoadGroup(withPicture);
        var sheet = workbook.GetSheetAt(0);
        var names = Names(workbook);
        var context = new TestCommandContext(workbook);
        var deletes = DeleteEach(sheet);
        deletes.ForEach(delete => delete.Apply(context).Success.Should().BeTrue());

        var (reopened, drawing) = SaveAndReopen(workbook);
        Names(reopened).Should().BeEmpty();
        drawing.Should().NotContain("grpSp");

        Enumerable.Reverse(deletes).ToList().ForEach(delete => delete.Revert(context));
        var (restored, restoredDrawing) = SaveAndReopen(workbook);
        Names(restored).Should().BeEquivalentTo(names);
        XDocument.Parse(restoredDrawing).Descendants(Xdr + "grpSp").Should().ContainSingle("the group comes back as a group");
    }

    [Fact]
    public void DeletingOneGroupMember_TakesOnlyItOutOfTheGroup()
    {
        var workbook = LoadGroup(withPicture: false);
        var sheet = workbook.GetSheetAt(0);
        var oval = sheet.DrawingShapes.Single(shape => shape.Name == "Oval 3");
        new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, oval.Id)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var (reopened, drawing) = SaveAndReopen(workbook);
        Names(reopened).Should().BeEquivalentTo(["Rectangle 2", "Connector 5"]);
        drawing.Should().Contain("grpSp");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingTheRowsUnderTheGroup_ThenSavingAndUndoing_BringsItsMembersBack(bool withPicture)
    {
        var workbook = LoadGroup(withPicture);
        var sheet = workbook.GetSheetAt(0);
        var names = Names(workbook);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 6, 3);
        delete.Apply(context).Success.Should().BeTrue();
        Names(SaveAndReopen(workbook).Workbook).Should().BeEmpty();

        delete.Revert(context);
        Names(SaveAndReopen(workbook).Workbook).Should().BeEquivalentTo(names);
    }

    // A rounded picture with a red outline and a shadow, a rectangle with a glow, and a text box.
    private const string FormattedDrawing = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">"""
        + """<xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>3</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:pic><xdr:nvPicPr><xdr:cNvPr id="2" name="Rounded"/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip r:embed="rId1"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x="609600" y="190500"/><a:ext cx="1219200" cy="762000"/></a:xfrm><a:prstGeom prst="roundRect"><a:avLst/></a:prstGeom><a:ln w="38100"><a:solidFill><a:srgbClr val="FF0000"/></a:solidFill></a:ln><a:effectLst><a:outerShdw blurRad="50800" dist="38100" dir="2700000"><a:prstClr val="black"><a:alpha val="40000"/></a:prstClr></a:outerShdw></a:effectLst></xdr:spPr></xdr:pic><xdr:clientData/></xdr:twoCellAnchor>"""
        + """<xdr:twoCellAnchor><xdr:from><xdr:col>5</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="3" name="Glowing"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="3048000" y="190500"/><a:ext cx="1219200" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:effectLst><a:glow rad="101600"><a:srgbClr val="00B050"><a:alpha val="60000"/></a:srgbClr></a:glow></a:effectLst></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>"""
        + """<xdr:twoCellAnchor><xdr:from><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>11</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="4" name="Words"/><xdr:cNvSpPr txBox="1"/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="5486400" y="190500"/><a:ext cx="1219200" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:effectLst><a:softEdge rad="63500"/></a:effectLst></xdr:spPr><xdr:txBody><a:bodyPr vertOverflow="clip" rtlCol="0" anchor="ctr"/><a:lstStyle/><a:p><a:r><a:rPr lang="en-US" sz="1100"/><a:t>Kept words</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>"""
        + "</xdr:wsDr>";

    private static Workbook LoadFormatted()
    {
        var parts = (Dictionary<string, string>)typeof(ExcelMadeShapeGroupSaveTests)
            .GetField("Parts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                var text = path switch
                {
                    "xl/drawings/drawing1.xml" => FormattedDrawing,
                    "[Content_Types].xml" => xml.Replace("<Default Extension=\"xml\"", "<Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"xml\""),
                    _ => xml,
                };
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(text);
            }

            using (var writer = new StreamWriter(archive.CreateEntry("xl/drawings/_rels/drawing1.xml.rels").Open()))
                writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="../media/image1.png"/></Relationships>""");
            using var image = archive.CreateEntry("xl/media/image1.png").Open();
            image.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));
        }

        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    private static string AnchorOf(string drawing, string name) =>
        XDocument.Parse(drawing).Root!.Elements()
            .Single(anchor => anchor.Descendants(Xdr + "cNvPr").First().Attribute("name")!.Value == name)
            .ToString(SaveOptions.DisableFormatting);

    private static IWorkbookCommand DeleteNamed(Sheet sheet, string name) =>
        sheet.Pictures.FirstOrDefault(picture => picture.Name == name) is { } picture
            ? new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Picture, picture.Id)
            : sheet.TextBoxes.FirstOrDefault(textBox => textBox.Name == name) is { } textBox
                ? new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.TextBox, textBox.Id)
                : new DeleteDrawingObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, sheet.DrawingShapes.Single(shape => shape.Name == name).Id);

    [Theory]
    [InlineData("Rounded", "prst=\"roundRect\"", "<a:srgbClr val=\"FF0000\" />", "<a:outerShdw")]
    [InlineData("Glowing", "<a:glow", "00B050", "")]
    [InlineData("Words", "<a:softEdge", "Kept words", "anchor=\"ctr\"")]
    public void UndoAfterASave_BringsTheObjectBack_WithAllItsFormatting(string name, string first, string second, string third)
    {
        var workbook = LoadFormatted();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = DeleteNamed(sheet, name);
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook).Drawing.Should().NotContain($"name=\"{name}\"");

        delete.Revert(context);
        var (reopened, drawing) = SaveAndReopen(workbook);
        var anchor = AnchorOf(drawing, name);
        foreach (var expected in new[] { first, second, third }.Where(text => text.Length > 0))
            anchor.Should().Contain(expected);
        Names(reopened).Should().Contain(name);
        reopened.GetSheetAt(0).Pictures.Where(picture => picture.Name == "Rounded")
            .Should().OnlyContain(picture => picture.ImageBytes!.Length > 0);

        // And it stays that way through later saves, redo and undo.
        AnchorOf(SaveAndReopen(workbook).Drawing, name).Should().Be(anchor);
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook).Drawing.Should().NotContain($"name=\"{name}\"");
        delete.Revert(context);
        AnchorOf(SaveAndReopen(workbook).Drawing, name).Should().Contain(first);
    }

    [Theory]
    [InlineData("Rounded", "roundRect")]
    [InlineData("Glowing", "<a:glow")]
    [InlineData("Words", "<a:softEdge")]
    public void AMoveResizeAndAltTextChangeAfterTheUndo_AreKept_WithTheFormatting(string name, string formatting)
    {
        var workbook = LoadFormatted();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = DeleteNamed(sheet, name);
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook);
        delete.Revert(context);

        // Move it two rows down and three columns right, make it wider, and give it alt text.
        dynamic item = (object?)sheet.Pictures.FirstOrDefault(p => p.Name == name)
            ?? (object?)sheet.TextBoxes.FirstOrDefault(t => t.Name == name)
            ?? sheet.DrawingShapes.Single(s => s.Name == name);
        var anchor = (CellAddress)item.Anchor;
        item.Anchor = anchor with { Row = anchor.Row + 2, Col = anchor.Col + 3 };
        item.Width = (double)item.Width + 40;
        item.AltText = "Described after undo";

        for (var save = 0; save < 2; save++)
        {
            var (reopened, drawing) = SaveAndReopen(workbook);
            var xml = AnchorOf(drawing, name);
            xml.Should().Contain(formatting).And.Contain("descr=\"Described after undo\"");
            var restored = Item(reopened.GetSheetAt(0), name);
            var moved = (CellAddress)restored.Anchor;
            (moved.Row, moved.Col).Should().Be((anchor.Row + 2, anchor.Col + 3));
            ((double)restored.Width).Should().BeApproximately((double)item.Width, 1);
            ((string?)restored.AltText).Should().Be("Described after undo");
        }
    }

    [Fact]
    public void ATextEditAfterTheUndo_IsKept()
    {
        var workbook = LoadFormatted();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = DeleteNamed(sheet, "Words");
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook);
        delete.Revert(context);

        sheet.TextBoxes.Single(t => t.Name == "Words").Text = "New words";
        for (var save = 0; save < 2; save++)
        {
            var (reopened, drawing) = SaveAndReopen(workbook);
            AnchorOf(drawing, "Words").Should().Contain("<a:softEdge").And.Contain("anchor=\"ctr\"");
            reopened.GetSheetAt(0).TextBoxes.Single(t => t.Name == "Words").Text.Should().Be("New words");
        }
    }

    private static dynamic Item(Sheet sheet, string name) =>
        (object?)sheet.Pictures.FirstOrDefault(p => p.Name == name)
            ?? (object?)sheet.TextBoxes.FirstOrDefault(t => t.Name == name)
            ?? sheet.DrawingShapes.Single(s => s.Name == name);

    [Fact]
    public void DeletingTheRowsUnderAFormattedPicture_ThenSavingAndUndoing_KeepsItsFormatting()
    {
        var workbook = LoadFormatted();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 2, 4);
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook);

        delete.Revert(context);
        var drawing = SaveAndReopen(workbook).Drawing;
        AnchorOf(drawing, "Rounded").Should().Contain("roundRect").And.Contain("<a:outerShdw");
        AnchorOf(drawing, "Glowing").Should().Contain("<a:glow");
    }

    [Fact]
    public void UndoAfterASave_PutsAGroupedObjectBackInsideItsGroup()
    {
        var workbook = LoadGroup(withPicture: false);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = DeleteNamed(sheet, "Oval 3");
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook);

        delete.Revert(context);
        var group = XDocument.Parse(SaveAndReopen(workbook).Drawing).Descendants(Xdr + "grpSp").Should().ContainSingle().Subject;
        group.Elements().Select(member => member.Descendants(Xdr + "cNvPr").FirstOrDefault()?.Attribute("name")?.Value)
            .Should().Equal("Grouped", null, "Rectangle 2", "Oval 3", "Connector 5");
    }

    [Fact]
    public void UndoingADeleteWithNoSaveBetween_StillKeepsTheObjectFromTheFile()
    {
        var workbook = LoadGroup(withPicture: false);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var deletes = DeleteEach(sheet);
        deletes.ForEach(delete => delete.Apply(context));
        Enumerable.Reverse(deletes).ToList().ForEach(delete => delete.Revert(context));

        sheet.DrawingShapes.Should().OnlyContain(shape => shape.IsSourceLoaded);
        SaveAndReopen(workbook).Drawing.Should().Contain("grpSp", "the untouched group is kept as Excel wrote it");
    }
}
