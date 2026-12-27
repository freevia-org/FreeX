using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class PermissionRangeEditPlannerTests
{
    private const string W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}";

    private static Paragraph ParagraphWith(params string[] text)
    {
        var paragraph = new Paragraph();
        foreach (var part in text)
            paragraph.Runs.Add(new Run(part));
        return paragraph;
    }

    private static void Mark(Paragraph paragraph, BookmarkBoundaryKind kind, int run, string id,
        params (string Name, string Value)[] attributes)
    {
        var values = new List<KeyValuePair<string, string>> { new(W + "id", id) };
        values.AddRange(attributes.Select(attribute => new KeyValuePair<string, string>(W + attribute.Name, attribute.Value)));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(kind, run, values));
    }

    [Fact]
    public void CompleteMutationMustFitOneGrantAcrossParagraphs()
    {
        var first = ParagraphWith("locked", "open");
        var second = ParagraphWith("open", "locked");
        Mark(first, BookmarkBoundaryKind.Start, 1, "7", ("edGrp", "everyone"));
        Mark(second, BookmarkBoundaryKind.End, 1, "7");
        var planner = PermissionRangeEditPlanner.Build([first, second]);

        planner.IsValid.Should().BeTrue();
        planner.ContainsMutation(new(0, 6), new(1, 4)).Should().BeTrue();
        planner.ContainsMutation(new(0, 5), new(1, 4)).Should().BeFalse();
        planner.ContainsMutation(new(0, 6), new(1, 5)).Should().BeFalse();
        planner.ContainsMutation(new(0, 6), new(0, 6)).Should().BeFalse();
        planner.ContainsMutation(new(1, 4), new(1, 4)).Should().BeFalse();
        planner.ContainsMutation(new(0, 7), new(0, 7)).Should().BeTrue();
        planner.ContainsMutation(new(1, 4), new(0, 6)).Should().BeFalse();
        planner.ContainsMutation(new(1, 5), new(1, 99)).Should().BeFalse();
    }

    [Fact]
    public void OnlyExplicitEditorOrEveryoneGrantsAreRecognized()
    {
        var p = ParagraphWith("a", "bc", "d", "ef", "g");
        Mark(p, BookmarkBoundaryKind.Start, 1, "1", ("ed", "editor@example.invalid"));
        Mark(p, BookmarkBoundaryKind.End, 2, "1");
        Mark(p, BookmarkBoundaryKind.Start, 3, "2", ("edGrp", "administrators"));
        Mark(p, BookmarkBoundaryKind.End, 4, "2");
        var unknown = PermissionRangeEditPlanner.Build([p]);
        unknown.ContainsMutation(new(0, 1), new(0, 3)).Should().BeFalse();
        var known = PermissionRangeEditPlanner.Build([p], "EDITOR@example.invalid");
        known.ContainsMutation(new(0, 1), new(0, 3)).Should().BeTrue();
        known.ContainsMutation(new(0, 4), new(0, 6)).Should().BeFalse();
    }

    [Theory]
    [InlineData("colFirst", "1")]
    [InlineData("displacedByCustomXml", "next")]
    [InlineData("unknown", "value")]
    [InlineData("edGrp", "administrators")]
    public void UnsupportedGrantNeverAuthorizesText(string attribute, string value)
    {
        var p = ParagraphWith("a", "bc", "d");
        Mark(p, BookmarkBoundaryKind.Start, 1, "1", (attribute, value));
        Mark(p, BookmarkBoundaryKind.End, 2, "1");
        PermissionRangeEditPlanner.Build([p]).ContainsMutation(new(0, 1), new(0, 3)).Should().BeFalse();
    }

    [Fact]
    public void MalformedStoryFailsClosedEvenWithAnotherValidGrant()
    {
        var p = ParagraphWith("a", "bc", "d");
        Mark(p, BookmarkBoundaryKind.Start, 1, "1", ("edGrp", "everyone"));
        Mark(p, BookmarkBoundaryKind.End, 2, "1");
        Mark(p, BookmarkBoundaryKind.End, 2, "9");
        var planner = PermissionRangeEditPlanner.Build([p]);
        planner.IsValid.Should().BeFalse();
        planner.ContainsMutation(new(0, 1), new(0, 3)).Should().BeFalse();
    }

    [Fact]
    public void UnclosedAndDuplicateIdsAreInvalid()
    {
        var p = ParagraphWith("a", "b", "c");
        Mark(p, BookmarkBoundaryKind.Start, 1, "01", ("edGrp", "everyone"));
        PermissionRangeEditPlanner.Build([p]).IsValid.Should().BeFalse();
        Mark(p, BookmarkBoundaryKind.Start, 2, "1", ("edGrp", "everyone"));
        Mark(p, BookmarkBoundaryKind.End, 3, "1");
        PermissionRangeEditPlanner.Build([p]).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ControlOwnedEndpointsFailClosed(bool startOwned, bool endOwned)
    {
        var p = ParagraphWith("a", "bc", "d");
        Mark(p, BookmarkBoundaryKind.Start, 1, "1", ("edGrp", "everyone"));
        Mark(p, BookmarkBoundaryKind.End, 2, "1");
        var control = new ContentControl(ContentControlKind.RichText);
        if (startOwned)
            p.PermissionBoundaries[0] = p.PermissionBoundaries[0] with { OwnerControl = control };
        if (endOwned)
            p.PermissionBoundaries[1] = p.PermissionBoundaries[1] with { OwnerControl = control };

        var planner = PermissionRangeEditPlanner.Build([p]);
        planner.IsValid.Should().BeFalse();
        planner.ContainsMutation(new(0, 1), new(0, 3)).Should().BeFalse();
    }

    [Fact]
    public void ExceptionsDoNotOverrideFinalOrOtherProtectionModesOrHistory()
    {
        var p = ParagraphWith("a", "bc", "d");
        Mark(p, BookmarkBoundaryKind.Start, 1, "1", ("edGrp", "everyone"));
        Mark(p, BookmarkBoundaryKind.End, 2, "1");
        var planner = PermissionRangeEditPlanner.Build([p]);
        var readOnly = RestrictEditingEnforcementPolicy.From(new ProtectionSettings(ProtectionMode.ReadOnly), false);
        planner.Allows(readOnly, RestrictEditingOperationKind.BodyTextEdit, new(0, 1), new(0, 3)).Should().BeTrue();
        planner.Allows(readOnly, RestrictEditingOperationKind.HistoryUndo, new(0, 1), new(0, 3)).Should().BeFalse();
        planner.Allows(readOnly with { IsMarkedAsFinal = true }, RestrictEditingOperationKind.BodyTextEdit,
            new(0, 1), new(0, 3)).Should().BeFalse();
        var forms = RestrictEditingEnforcementPolicy.From(new ProtectionSettings(ProtectionMode.FillingForms), false);
        planner.Allows(forms, RestrictEditingOperationKind.BodyTextEdit, new(0, 1), new(0, 3)).Should().BeFalse();
        planner.Allows(forms, RestrictEditingOperationKind.FormFieldEdit, new(0, 1), new(0, 3)).Should().BeTrue();
    }
}
