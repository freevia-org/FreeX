namespace FreeW.App.Presentation.DocumentView;

/// <summary>Physical page sizes in the logical, vertically stacked page coordinate space.</summary>
public sealed class DocumentPageStack
{
    private readonly List<(double Width, double Height)> _sizes = [];
    private readonly List<double> _tops = [];
    private readonly (double Width, double Height) _defaultSize;
    private readonly double _gap;

    public DocumentPageStack(double width, double height, double gap)
    {
        _defaultSize = (Math.Max(1, width), Math.Max(1, height));
        _gap = Math.Max(0, gap);
    }

    public void Reset()
    {
        _sizes.Clear();
        _tops.Clear();
    }

    public void SetPageSize(int page, double width, double height)
    {
        if (page < 0 || !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return;

        while (_sizes.Count <= page)
        {
            _tops.Add(_sizes.Count == 0 ? 0 : _tops[^1] + _sizes[^1].Height + _gap);
            _sizes.Add(_sizes.Count == 0 ? _defaultSize : _sizes[^1]);
        }
        if (_sizes[page] == (width, height))
            return;
        _sizes[page] = (width, height);
        for (var index = page + 1; index < _tops.Count; index++)
            _tops[index] = _tops[index - 1] + _sizes[index - 1].Height + _gap;
    }

    public (double Width, double Height) Size(int page) =>
        page >= 0 && page < _sizes.Count ? _sizes[page] : _sizes.Count == 0 ? _defaultSize : _sizes[^1];

    public double Top(int page)
    {
        page = Math.Max(0, page);
        if (page < _tops.Count)
            return _tops[page];
        return _tops.Count == 0 ? page * (_defaultSize.Height + _gap)
            : _tops[^1] + (page - _tops.Count + 1) * (_sizes[^1].Height + _gap);
    }

    public int PageAt(double offset)
    {
        if (offset <= 0)
            return 0;
        if (_tops.Count == 0)
            return Math.Max(0, (int)(offset / (_defaultSize.Height + _gap)));
        var index = _tops.BinarySearch(offset);
        if (index >= 0)
            return index;
        index = ~index - 1;
        if (index < _tops.Count - 1)
            return Math.Max(0, index);
        return index + Math.Max(0, (int)((offset - _tops[index]) / (_sizes[index].Height + _gap)));
    }
}
