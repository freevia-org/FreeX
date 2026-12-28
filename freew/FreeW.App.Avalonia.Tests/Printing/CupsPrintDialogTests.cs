namespace FreeW.App.Avalonia.Tests.Printing;

public sealed class CupsPrintDialogTests
{
    [Fact]
    public void Shared_fixed_collation_ignores_control_state()
    {
        var collation = Free.Shared.Shell.Avalonia.AvaloniaPrintDialogCollation.Fixed(true);

        collation.Resolve(selectedValue: false).Should().BeTrue();
    }

    [Theory]
    [InlineData(true, "collate=true")]
    [InlineData(false, "collate=false")]
    public void Selected_collation_reaches_cups_job(bool selected, string option)
    {
        var collate = Free.Shared.Shell.Avalonia.AvaloniaPrintDialogCollation.Selectable.Resolve(selected);
        var selection = new Free.Shared.AppServices.Printing.PrintSelection("printer", Copies: 3, Collate: collate);
        var job = Free.Shared.AppServices.Printing.CupsPrintCommandPlanner.Submit("document.pdf", selection, "printer");

        job.Arguments.Should().Contain(option);
        job.Arguments.Should().ContainInOrder("-n", "3");
    }

    [Theory]
    [InlineData(Free.Shared.AppServices.Printing.PrintSides.PrinterDefault, null)]
    [InlineData(Free.Shared.AppServices.Printing.PrintSides.OneSided, "sides=one-sided")]
    [InlineData(Free.Shared.AppServices.Printing.PrintSides.TwoSidedLongEdge, "sides=two-sided-long-edge")]
    [InlineData(Free.Shared.AppServices.Printing.PrintSides.TwoSidedShortEdge, "sides=two-sided-short-edge")]
    public void Selected_sides_reach_cups_job(Free.Shared.AppServices.Printing.PrintSides sides, string? option)
    {
        var selection = new Free.Shared.AppServices.Printing.PrintSelection("printer") { Sides = sides };
        var job = Free.Shared.AppServices.Printing.CupsPrintCommandPlanner.Submit("document.pdf", selection, "printer");
        if (option is null)
            job.Arguments.Should().NotContain(argument => argument.StartsWith("sides="));
        else
            job.Arguments.Should().Contain(option);
    }

    [Fact]
    public void Printer_properties_are_scoped_to_the_selected_queue()
    {
        var selection = new Free.Shared.AppServices.Printing.PrintSelection("office")
        {
            PrinterOptions = new("office", new Dictionary<string, string> { ["MediaType"] = "Glossy" })
        };
        var job = Free.Shared.AppServices.Printing.CupsPrintCommandPlanner.Submit("document.pdf", selection, "office");
        job.Arguments.Should().Contain("MediaType=Glossy");
    }

    [Fact]
    public void Dialog_delegates_chrome_submission_and_lifecycle_to_shared_workflow()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        var appSource = File.ReadAllText(Path.Combine(
            root,
            "freew",
            "FreeW.App.Avalonia",
            "Printing",
            "CupsPrintDialog.cs"));
        var sharedSource = File.ReadAllText(Path.Combine(
            root,
            "shared",
            "Free.Shared.Shell.Avalonia",
            "AvaloniaPrintDialogWorkflow.cs"));

        appSource.Should().Contain("CupsPrintDialog : FreeWDialogWindow");
        appSource.Should().Contain("AvaloniaPrintDialogWorkflow.ShowAsync");
        appSource.Should().Contain("Collation = AvaloniaPrintDialogCollation.Selectable");
        appSource.Should().Contain("CreateAdditionalContent");
        appSource.Should().Contain("Text = CreateText(currentPage, canPrintSelection)");
        appSource.Should().Contain("CurrentPage = currentPage");
        appSource.Should().Contain("PrintPageRangeKind.Current");
        appSource.Should().Contain("PrintPageRangeKind.Selection");
        appSource.Should().Contain("new PrintDialogText(");
        appSource.Should().Contain("CreatePrinterAccessory");
        appSource.Should().Contain("overrides.GetValueOrDefault(name)");
        appSource.Should().Contain("Sides = (sides?.SelectedItem as SidesChoice)?.Value");
        appSource.Should().Contain("ApplyCompactActionButtonChrome = true");
        appSource.Should().NotContain("PrintDialogSession");
        appSource.Should().Contain("sides = new ComboBox");
        appSource.Should().NotContain("FocusInvalidField");

        sharedSource.Should().Contain("PrintDialogSession.Start");
        sharedSource.Should().Contain("session.Submit");
        sharedSource.Should().Contain("PrintDialogSession.RangeVisibility");
        sharedSource.Should().Contain("PrintDialogText.DefaultEnglish");
        sharedSource.Should().Contain("AvaloniaPrintDialogCollation.Fixed(true)");
        sharedSource.Should().Contain("FocusInvalidField");
        sharedSource.Should().Contain("controls.Cancel.Click += (_, _) => dialog.Close();");
        sharedSource.Should().Contain("dialog.Opened += (_, _) => controls.Submit.Focus();");
        sharedSource.Should().Contain("if (args.Key != Key.Escape)");
        sharedSource.Should().Contain("args.Handled = true;");
        sharedSource.Should().NotContain("PrintSelectionPlanner.Build");
        sharedSource.Should().NotContain("int.TryParse");
    }
}
