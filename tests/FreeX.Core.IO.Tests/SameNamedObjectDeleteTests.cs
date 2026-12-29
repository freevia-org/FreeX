using System.IO.Compression;
using System.Reflection;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel lets two objects on a sheet have the same name. Deleting one of them and saving lost both
/// pictures (their image was taken out with the deleted one), or kept a deleted shape and moved the
/// other one onto its place, because the delete was recorded by name. A delete of an object whose name
/// another object still has is now recorded by its shape id, so only its own anchor is left out, and
/// undo after a save puts that one anchor back.
/// </summary>
public sealed class SameNamedObjectDeleteTests
{
    private const string Picture = """<xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>{0}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:pic><xdr:nvPicPr><xdr:cNvPr id="{4}" name="Picture 3"/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip r:embed="rId1"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1219200" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:twoCellAnchor>""";
    private const string Shape = """<xdr:twoCellAnchor><xdr:from><xdr:col>{0}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="{4}" name="Box"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1219200" cy="381000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>""";
    private const string TextBox = """<xdr:twoCellAnchor><xdr:from><xdr:col>{0}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="{4}" name="Note"/><xdr:cNvSpPr txBox="1"/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1219200" cy="381000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Note {4}</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>""";

    // Two of each, the second set ten rows below the first (rows 11 to 19 hold only the second set).
    // An object only some readers know (a slicer, for example), with the fallback copy Excel writes for
    // the others; both copies have the same id.
    private const string WithFallback = """<mc:AlternateContent xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"><mc:Choice xmlns:sle15="http://schemas.microsoft.com/office/drawing/2012/slicer" Requires="sle15"><xdr:twoCellAnchor><xdr:from><xdr:col>13</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>15</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>8</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="9" name="Region"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm><a:graphic><a:graphicData uri="http://schemas.microsoft.com/office/drawing/2010/slicer"><sle:slicer xmlns:sle="http://schemas.microsoft.com/office/drawing/2010/slicer" name="Region"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></mc:Choice><mc:Fallback><xdr:twoCellAnchor><xdr:from><xdr:col>13</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>15</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>8</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="9" name=""/><xdr:cNvSpPr><a:spLocks noTextEdit="1"/></xdr:cNvSpPr></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1828800" cy="2381250"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:t>Needs a newer Excel.</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></mc:Fallback></mc:AlternateContent>""";

    private static Workbook Load(bool sameIds = false, bool withFallback = false)
    {
        var second = sameIds ? 0 : 1;
        var parts = (Dictionary<string, string>)typeof(ExcelMadeShapeGroupSaveTests)
            .GetField("Parts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var drawing = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">"""
            + string.Format(Picture, 1, 1, 3, 5, 2) + string.Format(Picture, 5, 11, 7, 15, 2 + second)
            + string.Format(Shape, 1, 6, 3, 8, 4) + string.Format(Shape, 5, 16, 7, 18, 4 + second)
            + string.Format(TextBox, 9, 1, 11, 3, 6) + string.Format(TextBox, 9, 11, 11, 13, 6 + second)
            + (withFallback ? WithFallback : "")
            + "</xdr:wsDr>";
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                var text = path switch
                {
                    "xl/drawings/drawing1.xml" => drawing,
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

    private static Workbook SaveAndReopen(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return new XlsxFileAdapter().Load(saved);
    }

    // Where each object of a kind starts, as "row:col", in sorted order.
    private static string[] Places(Workbook workbook, SelectionPaneObjectKind kind, int? except = null)
    {
        var sheet = workbook.GetSheetAt(0);
        IEnumerable<CellAddress> anchors = kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures.Select(picture => picture.Anchor),
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes.Select(shape => shape.Anchor),
            _ => sheet.TextBoxes.Select(textBox => textBox.Anchor),
        };
        return [.. anchors.Where((_, index) => index != except).Select(anchor => $"{anchor.Row}:{anchor.Col}").Order(StringComparer.Ordinal)];
    }

    private static IWorkbookCommand Delete(Sheet sheet, SelectionPaneObjectKind kind, int index) =>
        new DeleteDrawingObjectCommand(sheet.Id, kind, kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures[index].Id,
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes[index].Id,
            _ => sheet.TextBoxes[index].Id,
        });

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture, 0, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, false)]
    // A file can also give the two the same id.
    [InlineData(SelectionPaneObjectKind.Picture, 0, true)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, true)]
    public void DeletingOneOfTwoSameNamedObjects_KeepsTheOther_AndUndoBringsItBack(SelectionPaneObjectKind kind, int index, bool sameIds)
    {
        var workbook = Load(sameIds);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var both = Places(workbook, kind);
        var kept = Places(workbook, kind, except: index);
        var others = new[] { SelectionPaneObjectKind.Picture, SelectionPaneObjectKind.Shape, SelectionPaneObjectKind.TextBox }
            .Where(other => other != kind).ToDictionary(other => other, other => Places(workbook, other));

        var delete = Delete(sheet, kind, index);
        delete.Apply(context).Success.Should().BeTrue();
        var saved = SaveAndReopen(workbook);
        Places(saved, kind).Should().Equal(kept);
        foreach (var (other, places) in others)
            Places(saved, other).Should().Equal(places);
        saved.GetSheetAt(0).Pictures.Should().OnlyContain(picture => picture.ImageBytes != null && picture.ImageBytes.Length > 0);

        delete.Revert(context);
        for (var save = 0; save < 2; save++)
            Places(SaveAndReopen(workbook), kind).Should().Equal(both);

        delete.Apply(context).Success.Should().BeTrue();
        Places(SaveAndReopen(workbook), kind).Should().Equal(kept);
        delete.Revert(context);
        Places(SaveAndReopen(workbook), kind).Should().Equal(both);
    }

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture, false, false)]
    [InlineData(SelectionPaneObjectKind.Picture, false, true)]
    [InlineData(SelectionPaneObjectKind.Picture, true, false)]
    [InlineData(SelectionPaneObjectKind.Picture, true, true)]
    [InlineData(SelectionPaneObjectKind.Shape, false, false)]
    [InlineData(SelectionPaneObjectKind.Shape, false, true)]
    [InlineData(SelectionPaneObjectKind.Shape, true, false)]
    [InlineData(SelectionPaneObjectKind.Shape, true, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, false, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, false, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, true, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, true, true)]
    public void DeletingBothSameNamedObjects_WithoutASaveBetween_SavesAndUndoesEachOne(SelectionPaneObjectKind kind, bool sameIds, bool saveBetweenUndos)
    {
        var workbook = Load(sameIds);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var both = Places(workbook, kind);
        var second = Places(workbook, kind, except: 0);
        var first = Delete(sheet, kind, 0);
        first.Apply(context).Success.Should().BeTrue();
        var last = Delete(sheet, kind, 0);
        last.Apply(context).Success.Should().BeTrue();

        Places(SaveAndReopen(workbook), kind).Should().BeEmpty();
        Places(SaveAndReopen(workbook), kind).Should().BeEmpty();

        // Undo brings back the second one deleted (the object that was second), then the first.
        last.Revert(context);
        if (saveBetweenUndos)
            Places(SaveAndReopen(workbook), kind).Should().Equal(second);
        first.Revert(context);
        for (var save = 0; save < 2; save++)
            Places(SaveAndReopen(workbook), kind).Should().Equal(both);
    }

    [Fact]
    public void DeletingTheRowsUnderOneSetOfSameNamedObjects_KeepsTheOtherSet()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        // The pictures move but don't size with cells, so like Excel the delete keeps them.
        var kinds = new[] { SelectionPaneObjectKind.Shape, SelectionPaneObjectKind.TextBox };
        var before = kinds.ToDictionary(kind => kind, kind => Places(workbook, kind));

        // Rows 12 to 20 hold only the second shape and text box.
        var delete = new DeleteRowsCommand(sheet.Id, 12, 9);
        delete.Apply(context).Success.Should().BeTrue();
        var saved = SaveAndReopen(workbook);
        foreach (var kind in kinds)
            Places(saved, kind).Should().Equal(before[kind].Where(place => int.Parse(place.Split(':')[0]) < 12));
        saved.GetSheetAt(0).Pictures.Should().HaveCount(2);

        delete.Revert(context);
        var restored = SaveAndReopen(workbook);
        foreach (var kind in kinds)
            Places(restored, kind).Should().Equal(before[kind]);
    }

    // Name and starting place of each object of a kind, in sorted order.
    private static string[] NamedPlaces(Workbook workbook, SelectionPaneObjectKind kind)
    {
        var sheet = workbook.GetSheetAt(0);
        IEnumerable<(string? Name, CellAddress Anchor)> items = kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures.Select(picture => (picture.Name, picture.Anchor)),
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes.Select(shape => (shape.Name, shape.Anchor)),
            _ => sheet.TextBoxes.Select(textBox => (textBox.Name, textBox.Anchor)),
        };
        return [.. items.Select(item => $"{item.Name}@{item.Anchor.Row}:{item.Anchor.Col}").Order(StringComparer.Ordinal)];
    }

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture, 0, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 0, true)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, true)]
public void AFormatEditOnOneOfTwoSameNamedObjects_SavesBothOnce_WithTheEdit(SelectionPaneObjectKind kind, int index, bool sameIds)
    {
        var workbook = Load(sameIds);
        var sheet = workbook.GetSheetAt(0);
        var places = NamedPlaces(workbook, kind);

        // A format edit makes the save write the object again from the model, as the edit commands do.
        switch (kind)
        {
            case SelectionPaneObjectKind.Picture:
                sheet.Pictures[index].RotationDegrees = 90;
                sheet.Pictures[index].IsSourceLoaded = false;
                break;
            case SelectionPaneObjectKind.Shape:
                sheet.DrawingShapes[index].FillColor = new CellColor(0xFF, 0x00, 0x00);
                sheet.DrawingShapes[index].IsSourceLoaded = false;
                break;
            default:
                sheet.TextBoxes[index].Text = "Edited";
                sheet.TextBoxes[index].IsSourceLoaded = false;
                break;
        }

        for (var save = 0; save < 3; save++)
        {
            var saved = SaveAndReopen(workbook);
            NamedPlaces(saved, kind).Should().Equal(places);
            var reopened = saved.GetSheetAt(0);
            switch (kind)
            {
                case SelectionPaneObjectKind.Picture:
                    reopened.Pictures.Count(picture => picture.RotationDegrees == 90).Should().Be(1);
                    reopened.Pictures.Should().OnlyContain(picture => picture.ImageBytes != null && picture.ImageBytes.Length > 0);
                    break;
                case SelectionPaneObjectKind.Shape:
                    reopened.DrawingShapes.Count(shape => shape.FillColor == new CellColor(0xFF, 0x00, 0x00)).Should().Be(1);
                    break;
                default:
                    reopened.TextBoxes.Select(textBox => textBox.Text).Should().Contain("Edited").And.HaveCount(2);
                    break;
            }
        }
    }

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture, 0, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 0, true)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, true)]
public void RenamingOneOfTwoSameNamedObjects_KeepsTheOther_AndUndoPutsTheNameBack(SelectionPaneObjectKind kind, int index, bool sameIds)
    {
        var workbook = Load(sameIds);
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var places = NamedPlaces(workbook, kind);
        var id = kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures[index].Id,
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes[index].Id,
            _ => sheet.TextBoxes[index].Id,
        };
        var oldName = places[0].Split('@')[0];
        var rename = new RenameSelectionPaneObjectCommand(sheet.Id, kind, id, "Renamed");
        rename.Apply(context).Success.Should().BeTrue();
        var expected = NamedPlaces(workbook, kind);
        expected.Should().Contain(place => place.StartsWith("Renamed@", StringComparison.Ordinal))
            .And.Contain(place => place.StartsWith(oldName + "@", StringComparison.Ordinal));

        for (var save = 0; save < 2; save++)
            NamedPlaces(SaveAndReopen(workbook), kind).Should().Equal(expected);

        rename.Revert(context);
        for (var save = 0; save < 2; save++)
            NamedPlaces(SaveAndReopen(workbook), kind).Should().Equal(places);
    }

    [Fact]
    public void TheFallbackCopyOfAnObject_KeepsItsId_WhenOneOfTwoSameIdObjectsIsDeleted()
    {
        var workbook = Load(sameIds: true, withFallback: true);
        var sheet = workbook.GetSheetAt(0);
        Delete(sheet, SelectionPaneObjectKind.Shape, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        for (var save = 0; save < 2; save++)
        {
            using var saved = new MemoryStream();
            new XlsxFileAdapter().Save(workbook, saved);
            using var archive = new ZipArchive(new MemoryStream(saved.ToArray()));
            using var reader = new StreamReader(archive.GetEntry("xl/drawings/drawing1.xml")!.Open());
            var drawing = reader.ReadToEnd();
            drawing.Should().Contain("<mc:Fallback>");
            drawing[drawing.IndexOf("<mc:Fallback>", StringComparison.Ordinal)..].Should().Contain("<xdr:cNvPr id=\"9\"");
            workbook = new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray()));
        }
    }

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture, 0, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, false)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, false)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, false)]
    [InlineData(SelectionPaneObjectKind.Picture, 0, true)]
    [InlineData(SelectionPaneObjectKind.Picture, 1, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 0, true)]
    [InlineData(SelectionPaneObjectKind.Shape, 1, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 0, true)]
    [InlineData(SelectionPaneObjectKind.TextBox, 1, true)]
    public void EditingOneOfTwoSameNamedObjects_DeletingTheOther_SavingAndUndoing_KeepsBoth(SelectionPaneObjectKind kind, int edited, bool rename)
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var places = Places(workbook, kind);
        if (rename)
        {
            var id = kind switch
            {
                SelectionPaneObjectKind.Picture => sheet.Pictures[edited].Id,
                SelectionPaneObjectKind.Shape => sheet.DrawingShapes[edited].Id,
                _ => sheet.TextBoxes[edited].Id,
            };
            new RenameSelectionPaneObjectCommand(sheet.Id, kind, id, "Renamed").Apply(context).Success.Should().BeTrue();
        }
        else
        {
            Edit(sheet, kind, edited);
        }

        var expected = NamedPlaces(workbook, kind);
        var delete = Delete(sheet, kind, 1 - edited);
        delete.Apply(context).Success.Should().BeTrue();
        NamedPlaces(SaveAndReopen(workbook), kind).Should().Equal(NamedPlaces(workbook, kind));

        delete.Revert(context);
        for (var save = 0; save < 2; save++)
        {
            var reopened = SaveAndReopen(workbook);
            NamedPlaces(reopened, kind).Should().Equal(expected);
            Places(reopened, kind).Should().Equal(places);
            if (!rename)
                Edited(reopened, kind).Should().Be(1);
        }
    }

    // A format edit, as the edit commands make it: the save writes the object again from the model.
    private static void Edit(Sheet sheet, SelectionPaneObjectKind kind, int index)
    {
        switch (kind)
        {
            case SelectionPaneObjectKind.Picture:
                sheet.Pictures[index].RotationDegrees = 90;
                sheet.Pictures[index].IsSourceLoaded = false;
                break;
            case SelectionPaneObjectKind.Shape:
                sheet.DrawingShapes[index].FillColor = new CellColor(0xFF, 0x00, 0x00);
                sheet.DrawingShapes[index].IsSourceLoaded = false;
                break;
            default:
                sheet.TextBoxes[index].Text = "Edited";
                sheet.TextBoxes[index].IsSourceLoaded = false;
                break;
        }
    }

    private static int Edited(Workbook workbook, SelectionPaneObjectKind kind)
    {
        var sheet = workbook.GetSheetAt(0);
        return kind switch
        {
            SelectionPaneObjectKind.Picture => sheet.Pictures.Count(picture => picture.RotationDegrees == 90),
            SelectionPaneObjectKind.Shape => sheet.DrawingShapes.Count(shape => shape.FillColor == new CellColor(0xFF, 0x00, 0x00)),
            _ => sheet.TextBoxes.Count(textBox => textBox.Text == "Edited"),
        };
    }
}
