using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel's File &gt; Options &gt; Advanced &gt; Formulas "Enable multi-threaded calculation" and
/// "Number of calculation threads" live in calcPr/@concurrentCalc and calcPr/@concurrentManualCount.
/// They load into <see cref="Workbook.ConcurrentCalculation"/> and
/// <see cref="Workbook.ConcurrentManualThreadCount"/> and are written back from the model.
/// </summary>
public sealed class CalcPrConcurrentCalculationTests
{
    [Fact]
    public void NewWorkbook_DefaultsToMultiThreadedAndWritesNoConcurrencyAttributes()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        workbook.ConcurrentCalculation.Should().BeTrue();
        workbook.ConcurrentManualThreadCount.Should().BeNull();

        using var saved = Save(workbook);
        ReadCalcPrAttribute(saved, "concurrentCalc").Should().BeNull();
        ReadCalcPrAttribute(saved, "concurrentManualCount").Should().BeNull();

        var reloaded = Load(saved);
        reloaded.ConcurrentCalculation.Should().BeTrue();
        reloaded.ConcurrentManualThreadCount.Should().BeNull();
    }

    [Fact]
    public void DisabledWithManualThreadCount_RoundTrips()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        workbook.ConcurrentCalculation = false;
        workbook.ConcurrentManualThreadCount = 6;

        using var saved = Save(workbook);
        ReadCalcPrAttribute(saved, "concurrentCalc").Should().Be("0");
        ReadCalcPrAttribute(saved, "concurrentManualCount").Should().Be("6");

        var reloaded = Load(saved);
        reloaded.ConcurrentCalculation.Should().BeFalse();
        reloaded.ConcurrentManualThreadCount.Should().Be(6);
    }

    [Fact]
    public void FullRebuildSave_ReEnablingMultiThreading_IsNotRevertedByStaleSourceCalcPr()
    {
        var seed = new Workbook();
        seed.AddSheet("Sheet1");
        seed.ConcurrentCalculation = false;
        seed.ConcurrentManualThreadCount = 2;
        using var source = Save(seed);

        var adapter = new XlsxFileAdapter();
        source.Position = 0;
        var workbook = adapter.Load(source);
        workbook.ConcurrentCalculation.Should().BeFalse();
        workbook.ConcurrentManualThreadCount.Should().Be(2);

        workbook.ConcurrentCalculation = true;
        workbook.ConcurrentManualThreadCount = null;
        workbook.AddSheet("Sheet2");

        using var resaved = new MemoryStream();
        adapter.Save(workbook, resaved);
        ReadCalcPrAttribute(resaved, "concurrentCalc").Should().NotBe("0");
        ReadCalcPrAttribute(resaved, "concurrentManualCount").Should().BeNull();

        var reloaded = Load(resaved);
        reloaded.ConcurrentCalculation.Should().BeTrue();
        reloaded.ConcurrentManualThreadCount.Should().BeNull();
    }

    [Fact]
    public void FullRebuildSave_DisablingMultiThreading_Persists()
    {
        var seed = new Workbook();
        seed.AddSheet("Sheet1");
        using var source = Save(seed);

        var adapter = new XlsxFileAdapter();
        source.Position = 0;
        var workbook = adapter.Load(source);
        workbook.ConcurrentCalculation = false;
        workbook.ConcurrentManualThreadCount = 12;
        workbook.AddSheet("Sheet2");

        using var resaved = new MemoryStream();
        adapter.Save(workbook, resaved);
        ReadCalcPrAttribute(resaved, "concurrentCalc").Should().Be("0");
        ReadCalcPrAttribute(resaved, "concurrentManualCount").Should().Be("12");
    }

    [Fact]
    public void NativeJson_RoundTripsConcurrencySettings()
    {
        var workbook = new Workbook("Threads");
        workbook.AddSheet("Sheet1");
        workbook.ConcurrentCalculation = false;
        workbook.ConcurrentManualThreadCount = 3;

        using var stream = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);

        loaded.ConcurrentCalculation.Should().BeFalse();
        loaded.ConcurrentManualThreadCount.Should().Be(3);
    }

    private static MemoryStream Save(Workbook workbook)
    {
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return stream;
    }

    private static Workbook Load(Stream stream)
    {
        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static string? ReadCalcPrAttribute(Stream xlsx, string attributeName)
    {
        xlsx.Position = 0;
        using var archive = new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true);
        using var entryStream = archive.GetEntry("xl/workbook.xml")!.Open();
        var document = XDocument.Load(entryStream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return document.Root?.Element(ns + "calcPr")?.Attribute(attributeName)?.Value;
    }
}
