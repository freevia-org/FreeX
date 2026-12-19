using FreeW.Core.Model;

namespace FreeW.App.Presentation.Ribbon;

/// <summary>
/// Owns the renderer-neutral mail-merge session and record shaping used by both FreeW hosts.
/// Renderers remain responsible for dialogs, editor mutations, focus, and native status presentation.
/// </summary>
public sealed class MailMergeSession
{
    public MergeData? Data { get; set; }

    /// <summary>
    /// The complete recipient list as it was loaded, before any recipient was excluded, filtered out or
    /// re-ordered. <see cref="Data"/> is the working subset the merge runs over; Edit Recipient List
    /// works from this full list so an excluded recipient can be included again. Null with no list.
    /// </summary>
    public MergeData? SourceData { get; private set; }

    public MailMergeOutputMode Mode { get; set; } = MailMergeOutputMode.Letters;

    public TextDocument? Template { get; set; }

    public int CurrentIndex { get; set; }

    public FieldMapping? Mapping { get; set; }

    // Parallel to Data.Rows: the 1-based row number each currently-active record held in the ORIGINAL,
    // unfiltered/unsorted recipient list as loaded by MailMergeSessionWorkflow.LoadRecipients. Word's
    // MERGEREC field must report this original position, not the record's position after Edit Recipient
    // List has filtered/reordered Data. This lives on the session (not on MailMergeSessionWorkflow)
    // because every ribbon command constructs a fresh MailMergeSessionWorkflow(session) per click --
    // only MailMergeSession itself survives across clicks.
    internal IReadOnlyList<int> OriginalRecordNumbers { get; set; } = [];

    // r174 remediation: true once Filter & Sort Recipients has actually narrowed the list. An
    // empty recipient list has two quite different causes -- every row filtered out, or a list
    // that arrived with no data rows in the first place (the Select Recipients dialog seeds just a
    // header line, so confirming it without typing rows lands exactly there) -- and they need
    // different advice. Deciding from Data being non-null cannot tell them apart, and told a user
    // who had never opened the filter dialog that their filter excluded everyone.
    public bool HasFilteredRecipients { get; set; }

    public bool IsPreviewing => Template is not null;

    public TextDocument? EndPreview()
    {
        var template = Template;
        Template = null;
        CurrentIndex = 0;
        return template;
    }

    public MergeData Load(MergeData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        Data = data;
        SourceData = data;
        Mapping = MailMerge.AutoMatchFields(data.Header);
        Template = null;
        CurrentIndex = 0;
        // Loading (or replacing) the recipient list is the one Data mutation, besides Clear(), that
        // ApplyRecipientFilter does not perform -- so it owns resetting the filtered marker itself
        // rather than leaning on every caller to remember it. A freshly loaded list is never "filtered
        // to zero"; only ApplyRecipientFilter sets this true again, deliberately, after this returns.
        HasFilteredRecipients = false;
        return data;
    }

    public void SetMode(MailMergeOutputMode mode)
    {
        Mode = mode;
        Template = null;
        CurrentIndex = 0;
    }

    public void Clear()
    {
        Data = null;
        SourceData = null;
        Template = null;
        CurrentIndex = 0;
        Mode = MailMergeOutputMode.Letters;
        Mapping = null;
        // A cleared session has no recipient list at all, so no filter can be the reason it is empty --
        // reset here, on the same method that nulls Data, so this can't be forgotten by a future Data
        // mutator the way MailMergeSessionWorkflow.Clear() forgot it (round 175 finding).
        HasFilteredRecipients = false;
    }

    public IReadOnlyDictionary<string, string> AugmentRow(
        IReadOnlyDictionary<string, string> row,
        string greetingFormat = "Dear")
        => AugmentRow(row, Mapping ?? new FieldMapping(), greetingFormat);

    public static IReadOnlyDictionary<string, string> AugmentRow(
        IReadOnlyDictionary<string, string> row, FieldMapping mapping, string greetingFormat = "Dear")
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(mapping);

        var augmented = new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase);
        if (!augmented.ContainsKey("AddressBlock"))
            augmented["AddressBlock"] = MailMerge.ComposeAddressBlock(row, mapping);
        if (!augmented.ContainsKey("GreetingLine"))
            augmented["GreetingLine"] = MailMerge.ComposeGreetingLine(row, mapping, greetingFormat);
        return augmented;
    }

    public MergeData BuildAugmentedData(IReadOnlyList<int> rowIndexes)
    {
        ArgumentNullException.ThrowIfNull(rowIndexes);
        if (Data is not { } data)
            throw new InvalidOperationException("Mail merge recipients have not been loaded.");
        if (rowIndexes.Any(index => index < 0 || index >= data.Count))
            throw new ArgumentOutOfRangeException(nameof(rowIndexes));

        var header = data.Header.ToList();
        AddHeaderIfMissing(header, "AddressBlock");
        AddHeaderIfMissing(header, "GreetingLine");

        var rows = rowIndexes
            .Select(index =>
            {
                var augmented = AugmentRow(data.Rows[index]);
                return (IReadOnlyList<string>)header
                    .Select(name => augmented.TryGetValue(name, out var value) ? value : string.Empty)
                    .ToList();
            })
            .ToList();

        return new MergeData(header, rows);
    }

    public IReadOnlyList<IReadOnlyList<Paragraph>> BuildLabelCellContents(
        TextDocument template,
        int capacity)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (capacity <= 0 || Data is not { Count: > 0 } data)
            return [];

        var state = new MergeState();
        var contents = new List<IReadOnlyList<Paragraph>>(Math.Min(capacity, data.Count));
        var recordIndex = 0;

        while (contents.Count < capacity && recordIndex < data.Count)
        {
            state.SequenceNumber++;
            var merged = MailMerge.MergeRecordWithRules(
                template,
                AugmentRow(data.Rows[recordIndex]),
                state,
                recordIndex + 1);
            if (state.SkipRecordRequested)
            {
                state.SequenceNumber--;
                recordIndex++;
                continue;
            }

            contents.Add(merged.Blocks.OfType<Paragraph>().ToList());
            recordIndex += state.AdvanceRecordRequested ? 2 : 1;
        }

        return contents;
    }

    private static void AddHeaderIfMissing(List<string> header, string name)
    {
        if (!header.Contains(name, StringComparer.OrdinalIgnoreCase))
            header.Add(name);
    }
}
