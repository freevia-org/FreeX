using System.IO.Compression;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A form control's caption as Excel shows it, from the VML Excel writes: a control renamed in
/// Excel keeps its shape id in o:spid and takes its name as the VML id, and Excel wraps a caption
/// inside its text when it writes the part, which is white space and not a line break.
/// </summary>
public sealed class XlsxFormControlCaptionTests
{
    [Fact]
    public void ARenamedControl_WithAWrappedCaption_ShowsItAsExcelDoes()
    {
        using var package = Rewrite(ExcelMadeFormControlResaveTests.CreateExcelMadePackage(), "xl/drawings/vmlDrawing1.vml", vml => vml
            .Replace("<v:shape id=\"_x0000_s1025\"", "<v:shape id=\"chkEnabled\" o:spid=\"_x0000_s1025\"", StringComparison.Ordinal)
            .Replace(">Enabled</font>", ">Enabled\n   now</font>", StringComparison.Ordinal));

        var control = new XlsxFileAdapter().Load(package).GetSheetAt(0).FormControls.Should().ContainSingle().Subject;

        control.Caption.Should().Be("Enabled now");
    }

    private static MemoryStream Rewrite(MemoryStream source, string path, Func<string, string> change)
    {
        var output = new MemoryStream();
        using (var input = new ZipArchive(source, ZipArchiveMode.Read))
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                var text = reader.ReadToEnd();
                if (entry.FullName == path)
                {
                    var changed = change(text);
                    changed.Should().NotBe(text, "the fixture still has what the test changes");
                    text = changed;
                }

                using var writer = new StreamWriter(archive.CreateEntry(entry.FullName).Open());
                writer.Write(text);
            }
        }

        output.Position = 0;
        return output;
    }
}
