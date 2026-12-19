namespace FreeW.Core.Model;

/// <summary>Applies a catalog table style and its border intent as one reversible document edit.</summary>
public sealed class ApplyTableStyleCommand(int blockIndex, DocumentTableStyle style, TableParagraphAddress? nestedAddress) : IDocumentCommand
{
    public ApplyTableStyleCommand(int blockIndex, DocumentTableStyle style) : this(blockIndex, style, null) { }
    private string? _previousStyleId;
    private TableFormatting? _previousFormatting;
    private bool _captured;
    private bool _applied;

    public string Label => "Apply Table Style";

    public void Apply(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!InsertTableRowCommand.TryGetTable(context, blockIndex, nestedAddress, out var table))
        {
            return;
        }

        if (!_captured)
        {
            _previousStyleId = table.TableStyleId;
            _previousFormatting = table.Formatting;
            _captured = true;
        }

        table.TableStyleId = style.WordStyleId;
        table.Formatting = table.Formatting with { Borders = style.Borders };
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied
            || _previousFormatting is null
            || !InsertTableRowCommand.TryGetTable(context, blockIndex, nestedAddress, out var table))
        {
            return;
        }

        table.TableStyleId = _previousStyleId;
        table.Formatting = _previousFormatting;
        _applied = false;
    }
}
