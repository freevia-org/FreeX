using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class ParagraphDecorationLiteralProjectionTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("style")]
    [InlineData("direct")]
    public void LiteralSourcesRetainIdentityAndEqualityThroughRepeatedResolveAndPaletteChanges(string origin)
    {
        var border=new ParagraphBorder("#aBcD12",1);
        var color=border.Edges.Bottom!.Color!;
        var automatic=WordParagraphColor.Literal("auto");
        var shading=new ParagraphShading { Background=color,Foreground=automatic,PatternToken="pct25" };
        var raw=new ParagraphFormatting { BorderDefinition=border,Shading=shading };
        var document=new TextDocument();var paragraph=new Paragraph("literal source");document.Blocks.Add(paragraph);
        if(origin=="default")document.DefaultParagraph=raw;
        else if(origin=="style")
        {
            document.Styles["LiteralStyle"]=new DocumentStyle { Id="LiteralStyle",Name="Literal style",Paragraph=raw };
            paragraph.StyleId="LiteralStyle";
        }
        else paragraph.Formatting=raw;
        var paragraphSource=paragraph.Formatting;var before=JsonSerializer.Serialize(raw);
        var originalHash=border.GetHashCode();
        for(var pass=0;pass<3;pass++)
        {
            if(pass==1)document.Theme=document.Theme with
            { ColorScheme=document.Theme.ColorScheme with { Accent1="991144",Dark1="112233",Light1="EEEEDD" } };
            var effective=ParagraphStyleCascade.Resolve(document,paragraph);
            effective.Border.Should().Be(border);effective.Border!.GetHashCode().Should().Be(originalHash);
            effective.Shading.Should().Be(shading);
            effective.Border.Edges.Bottom!.Color.Should().BeSameAs(color);
            effective.Shading!.Background.Should().BeSameAs(color);effective.Shading.Foreground.Should().BeSameAs(automatic);
            effective.ShadingColorHex.Should().Be("#ABCD12");effective.Shading.Foreground!.ColorHex.Should().BeNull();
            color.LiteralToken.Should().Be("aBcD12");automatic.LiteralToken.Should().Be("auto");
            color.Theme.Should().BeNull();automatic.Theme.Should().BeNull();
            paragraph.Formatting.Should().BeSameAs(paragraphSource);JsonSerializer.Serialize(raw).Should().Be(before);
        }
        if(origin=="default")document.DefaultParagraph.Should().BeSameAs(raw);
        if(origin=="style")document.Styles["LiteralStyle"].Paragraph.Should().BeSameAs(raw);
    }
}
