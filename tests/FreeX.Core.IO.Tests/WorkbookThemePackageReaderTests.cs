using System.IO.Compression;
using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class WorkbookThemePackageReaderTests
{
    [Fact]
    public void Load_ResolvesThemeManagerRelationshipAndPreservesNativeSchemes()
    {
        using var package = CreatePackage(ThemeXml);
        var theme = WorkbookThemePackageReader.Load(package);

        Assert.True(package.CanRead);
        Assert.Equal("Example", theme.Name);
        Assert.Equal("Heading", theme.MajorFontName);
        Assert.Equal("Body", theme.MinorFontName);
        Assert.Equal(new CellColor(16, 32, 48), theme.GetColor(WorkbookThemeColorSlot.Accent1));
        Assert.Contains("Script Face", theme.NativeFontSchemeXml);
        Assert.Contains("Contract Effects", theme.NativeFormatSchemeXml);

        var workbook = new Workbook("Theme") { Theme = theme };
        workbook.AddSheet("Sheet1");
        using var xlsx = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, xlsx);
        xlsx.Position = 0;
        var reloaded = adapter.Load(xlsx).Theme;
        Assert.Equal(theme.Name, reloaded.Name);
        Assert.Equal(theme.GetColor(WorkbookThemeColorSlot.Accent1), reloaded.GetColor(WorkbookThemeColorSlot.Accent1));
        Assert.Contains("Script Face", reloaded.NativeFontSchemeXml);
        Assert.Contains("Contract Effects", reloaded.NativeFormatSchemeXml);
    }

    [Fact]
    public void Load_RejectsNonThemePart()
    {
        using var package = CreatePackage("<notTheme />");
        Assert.Throws<InvalidDataException>(() => WorkbookThemePackageReader.Load(package));
    }

    [Fact]
    public void Load_DoesNotFollowExternalThemeRelationship()
    {
        using var package = CreatePackage(ThemeXml, external: true);
        Assert.Throws<InvalidDataException>(() => WorkbookThemePackageReader.Load(package));
    }

    private static MemoryStream CreatePackage(string themeXml, bool external = false)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="doc" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="theme/themeManager.xml"/>
                </Relationships>
                """);
            Write("theme/_rels/themeManager.xml.rels", $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="theme" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme" Target="custom%20theme.xml" {(external ? "TargetMode=\"External\"" : "")}/>
                </Relationships>
                """);
            Write("theme/custom theme.xml", themeXml);

            void Write(string name, string text)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(text);
            }
        }
        stream.Position = 0;
        return stream;
    }

    private const string ThemeXml = """
        <a:theme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Example">
          <a:themeElements>
            <a:clrScheme name="Colors"><a:accent1><a:srgbClr val="102030"/></a:accent1></a:clrScheme>
            <a:fontScheme name="Fonts">
              <a:majorFont><a:latin typeface="Heading"/><a:ea typeface=""/><a:cs typeface=""/><a:font script="Jpan" typeface="Script Face"/></a:majorFont>
              <a:minorFont><a:latin typeface="Body"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont>
            </a:fontScheme>
            <a:fmtScheme name="Contract Effects"/>
          </a:themeElements>
        </a:theme>
        """;
}
