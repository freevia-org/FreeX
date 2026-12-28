using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A rule with "Ignore blank", "Show input message" or "Show error alert" cleared is written
/// without those attributes (the schema default is false). Loading must keep them cleared: they
/// used to come back set, so a file made in Excel lost the setting when FreeX saved it.
/// </summary>
public sealed class DataValidationBlankFlagRoundTripTests
{
    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public void ClearedFlags_SurviveSaveAndLoad(bool allowBlank, bool showInput, bool showError, bool showDropdown)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 2, 7), new CellAddress(sheet.Id, 6, 7)),
            Type = DvType.List,
            Formula1 = "\"a,b\"",
            AllowBlank = allowBlank,
            ShowInputMessage = showInput,
            ShowErrorMessage = showError,
            ShowDropdown = showDropdown,
            PromptMessage = "pick",
            ErrorMessage = "no",
        });

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);

        var dv = loaded.Sheets[0].DataValidations.Should().ContainSingle().Subject;
        dv.AllowBlank.Should().Be(allowBlank);
        dv.ShowInputMessage.Should().Be(showInput);
        dv.ShowErrorMessage.Should().Be(showError);
        dv.ShowDropdown.Should().Be(showDropdown);
    }
}
