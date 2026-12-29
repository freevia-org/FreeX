using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FreeW.App.Host;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class FootnoteBeneathTextTests
{
    [StaFact]
    public void Screen_BeneathTextMovesBandUpWithoutChangingPageHeight()
    {
        var bottom = BuildBox(FootnotePlacement.PageBottom);
        var beneath = BuildBox(FootnotePlacement.BeneathText);
        if (bottom.Parent is Panel bottomParent) bottomParent.Children.Remove(bottom);
        if (beneath.Parent is Panel beneathParent) beneathParent.Children.Remove(beneath);
        static (double Shift, double Height) Layout(PageBox box)
        {
            using var source = new HwndSource(new HwndSourceParameters("Footnote placement test")
            {
                Width = 900, Height = 1200, WindowStyle = 0
            });
            source.RootVisual = box;
            box.Measure(new Size(900, double.PositiveInfinity));
            box.Arrange(new Rect(box.DesiredSize));
            box.UpdateLayout();
            box.RefreshFootnotePlacement?.Invoke();
            var region = ((Grid)box.Child).Children.Cast<UIElement>().Single(e => Grid.GetRow(e) == 2);
            return (region.RenderTransform.Value.OffsetY, box.ActualHeight);
        }
        var bottomLayout = Layout(bottom);
        var beneathLayout = Layout(beneath);
        bottomLayout.Shift.Should().Be(0);
        beneathLayout.Shift.Should().BeLessThan(-100);
        beneathLayout.Height.Should().BeApproximately(bottomLayout.Height, 0.5);
    }

    [StaFact]
    public void Print_BeneathTextMovesSeparatorUp()
    {
        var bottom = SeparatorY(FootnotePlacement.PageBottom);
        var beneath = SeparatorY(FootnotePlacement.BeneathText);
        beneath.Should().BeLessThan(bottom - 100);
    }

    [StaFact]
    public void SectionPlacementOverridesDocumentDefault()
    {
        var doc = BuildDocument(FootnotePlacement.BeneathText);
        var page = new PageSettings { FootnoteNumbering = new SectionNoteNumbering { Placement = FootnotePlacement.PageBottom } };
        WpfFootnotePlacement.Resolve(doc, page).Should().Be(FootnotePlacement.PageBottom);
        WpfFootnotePlacement.Resolve(doc, new PageSettings()).Should().Be(FootnotePlacement.BeneathText);
    }

    private static PageBox BuildBox(FootnotePlacement placement)
    {
        var editor = new DocumentView();
        editor.LoadModel(BuildDocument(placement));
        editor.CommitToModel();
        return PaginatedEditorPanel.Build(editor).PageBoxes[0];
    }

    private static double SeparatorY(FootnotePlacement placement)
    {
        var editor = new DocumentView();
        editor.LoadModel(BuildDocument(placement));
        editor.CommitToModel();
        var paginator = PrintLayout.BuildPaginator(editor);
        var page = paginator.GetPage(0);
        var root = (Visual)page.Visual;
        var lines = new List<double>();
        void Visit(Visual visual)
        {
            void DrawingLines(Drawing drawing)
            {
                if (drawing is GeometryDrawing { Geometry: LineGeometry line, Pen.Thickness: 0.75 })
                    lines.Add(visual.TransformToAncestor(root).Transform(line.StartPoint).Y);
                if (drawing is System.Windows.Media.DrawingGroup group)
                    foreach (var child in group.Children) DrawingLines(child);
            }
            if (VisualTreeHelper.GetDrawing(visual) is { } drawing) DrawingLines(drawing);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child) Visit(child);
        }
        Visit(root);
        return lines.Single();
    }

    private static TextDocument BuildDocument(FootnotePlacement placement)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.FootnoteNumbering.Placement = placement;
        doc.Footnotes[1] = new Footnote(1, "Footnote body");
        var paragraph = new Paragraph("Short body");
        paragraph.Runs.Add(Run.FootnoteReference(1));
        doc.Blocks.Add(paragraph);
        return doc;
    }
}
