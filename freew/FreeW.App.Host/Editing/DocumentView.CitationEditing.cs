using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

public sealed partial class DocumentView
{
    public event Action<DocumentView, ComplexField>? CitationEditRequested;

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        var pointer = e.CursorLeft < 0
            ? CaretPosition
            : GetPositionFromPoint(Mouse.GetPosition(this), snapToText: true);
        var field = (ComplexFieldRunAtPointer(pointer)?.Tag as ComplexFieldMarker)?.Field;
        if (IsReadOnly || field is null || !CitationFieldEditing.TryRead(field, out _))
        {
            base.OnContextMenuOpening(e);
            return;
        }

        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = this };
        var edit = new MenuItem { Header = UiText.Get("CitationOptions_MenuLabel") };
        edit.Click += (_, _) => CitationEditRequested?.Invoke(this, field);
        menu.Items.Add(edit);
        menu.Items.Add(new Separator());
        foreach (var (label, command) in new[]
        {
            ("Cut", ApplicationCommands.Cut),
            ("Copy", ApplicationCommands.Copy),
            ("Paste", ApplicationCommands.Paste),
            ("Select All", ApplicationCommands.SelectAll)
        })
            menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = this });
        menu.IsOpen = true;
    }

    public void ApplyCitationOptions(ComplexField field, IReadOnlyList<CitationFieldOptions> options)
    {
        if (IsReadOnly)
            return;
        CommitToModel();
        if (ReferenceEdits.EditCitation(field, options))
            Render();
    }
}
