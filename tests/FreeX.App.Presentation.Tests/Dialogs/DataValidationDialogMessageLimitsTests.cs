using FluentAssertions;
using FreeX.App.Presentation.Dialogs;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Dialogs;

public sealed class DataValidationDialogMessageLimitsTests
{
    [Theory]
    [InlineData(DvMessageField.PromptTitle, 32)]
    [InlineData(DvMessageField.PromptMessage, 255)]
    [InlineData(DvMessageField.ErrorTitle, 32)]
    [InlineData(DvMessageField.ErrorMessage, 224)]
    public void ValidateMessageLengths_AcceptsLimitAndRejectsOneMore(DvMessageField field, int limit)
    {
        var atLimit = WithField(new DataValidationRuleEditorInput(), field, new string('a', limit));
        DataValidationDialogPlanner.ValidateMessageLengths(atLimit).Should().BeNull();

        var tooLong = WithField(atLimit, field, new string('a', limit + 1));
        DataValidationDialogPlanner.ValidateMessageLengths(tooLong).Should().Be(new DvMessageLengthError(field, limit));
    }

    [Fact]
    public void ImportedOversizedMessages_ArePreservedUntilTheirFieldIsEdited()
    {
        var original = new DataValidation
        {
            PromptTitle = " " + new string('a', 32) + " ",
            ErrorMessage = new string('b', 225)
        };
        var input = new DataValidationRuleEditorInput
        {
            OriginalRule = original,
            PromptTitle = original.PromptTitle,
            ErrorMessage = original.ErrorMessage,
            ErrorTitle = " new title "
        };

        DataValidationDialogPlanner.ValidateMessageLengths(input).Should().BeNull();
        var saved = DataValidationDialogPlanner.CreateRule(input);
        saved.PromptTitle.Should().Be(original.PromptTitle);
        saved.ErrorMessage.Should().Be(original.ErrorMessage);
        saved.ErrorTitle.Should().Be("new title");

        var edited = input with { ErrorMessage = new string('c', 225) };
        DataValidationDialogPlanner.ValidateMessageLengths(edited)
            .Should().Be(new DvMessageLengthError(DvMessageField.ErrorMessage, 224));
    }

    private static DataValidationRuleEditorInput WithField(
        DataValidationRuleEditorInput input, DvMessageField field, string value) => field switch
        {
            DvMessageField.PromptTitle => input with { PromptTitle = value },
            DvMessageField.PromptMessage => input with { PromptMessage = value },
            DvMessageField.ErrorTitle => input with { ErrorTitle = value },
            _ => input with { ErrorMessage = value }
        };
}
