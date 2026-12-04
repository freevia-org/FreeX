using System.Xml.Linq;
using FreeW.Core.Model;
using static FreeW.Core.IO.Ooxml;

namespace FreeW.Core.IO;

public static partial class DocxWriter
{
    private static XElement? BuildParagraphIndentation(ParagraphFormatting formatting, bool rtl)
    {
        var element = new XElement(W + "ind");
        if (formatting.LogicalIndents is { } native)
        {
            var axes = native.Authored(formatting, rtl);
            Add("start", axes.StartPt); Add("end", axes.EndPt);
            Add("left", axes.LeftPt); Add("right", axes.RightPt);
        }
        else if (formatting.IndentLeftPt != 0 || formatting.IndentRightPt != 0 || formatting.FirstLineIndentPt != 0
            || formatting.IndentLeftIsSet || formatting.IndentRightIsSet || formatting.FirstLineIndentIsSet)
        {
            var ownsEdges = formatting.IndentLeftIsSet || formatting.IndentRightIsSet || formatting.FirstLineIndentIsSet;
            if (!ownsEdges || formatting.IndentLeftIsSet || formatting.IndentLeftPt != 0) Add("left", formatting.IndentLeftPt);
            if (!ownsEdges || formatting.IndentRightIsSet || formatting.IndentRightPt != 0) Add("right", formatting.IndentRightPt);
        }
        if (formatting.FirstLineIndentPt < 0) Add("hanging", -formatting.FirstLineIndentPt);
        else if (formatting.FirstLineIndentPt > 0 || formatting.FirstLineIndentIsSet) Add("firstLine", formatting.FirstLineIndentPt);
        return element.HasAttributes ? element : null;

        void Add(string name, double? value)
        {
            if (value is { } points) element.Add(new XAttribute(W + name, PointsToDxa(points)));
        }
    }
}
