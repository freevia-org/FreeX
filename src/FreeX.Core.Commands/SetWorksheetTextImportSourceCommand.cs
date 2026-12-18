using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Updates the refresh settings together with the imported cells.</summary>
public sealed class SetWorksheetTextImportSourceCommand(SheetId sheetId, WorksheetTextImportSource source) : IWorkbookCommand
{
    private WorksheetTextImportSource? _previous;
    private int _index;
    private bool _applied;
    public string Label => "Import Data";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!source.IsValid)
            return new CommandOutcome(false, "Invalid text import source.");
        _applied = false;
        var sources = ctx.GetSheet(sheetId).TextImportSources;
        _index = sources.FindIndex(item => item.Row == source.Row && item.Col == source.Col);
        _previous = _index < 0 ? null : sources[_index];
        if (_previous == source)
            return new CommandOutcome(true, IsNoOp: true);
        if (_index < 0)
        {
            _index = sources.Count;
            sources.Add(source);
        }
        else
            sources[_index] = source;
        _applied = true;
        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied) return;
        var sources = ctx.GetSheet(sheetId).TextImportSources;
        if (_previous is null)
            sources.RemoveAt(_index);
        else
            sources[_index] = _previous;
        _applied = false;
    }
}
