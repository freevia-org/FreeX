using System.Reflection;
using System.Text.RegularExpressions;
using FreeX.Ribbon.Definitions;
using FreeX.App.Avalonia.Tests.Parity;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// WPF/Avalonia ribbon command-wiring parity: every canonical command id the WPF host wires to a handler
/// (<c>FreeXRibbonHandlerMap.g.cs</c>) must also have a command object in the shipping Avalonia
/// registry. This does not prove enabled state or behavior.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaRibbonCommandWiringParityTests
{
    private static string Root => TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");

    private static IReadOnlySet<string> WpfWiredCommandIds()
    {
        var text = File.ReadAllText(Path.Combine(Root, "src", "FreeX.App.Host", "Ribbon", "FreeXRibbonHandlerMap.g.cs"));
        var constants = typeof(FreeXRibbonCommandIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(text, @"^\s*\[(?:FreeXRibbonCommandIds\.(?<c>\w+)|""(?<s>(?:[^""\\]|\\.)*)"")\]\s*=\s*new\(", RegexOptions.Multiline))
        {
            ids.Add(match.Groups["c"].Success
                ? constants[match.Groups["c"].Value]
                : Regex.Unescape(match.Groups["s"].Value));
        }

        return ids;
    }

    [Fact]
    public async Task EveryWpfWiredRibbonCommand_IsRegisteredInAvaloniaRibbon()
    {
        WpfWiredCommandIds().Count.Should().BeGreaterThan(500, "the WPF handler map must parse");
        var registered = await ShippingRibbonBindingInventory.ReadRegisteredIdsAsync();
        var missing = WpfWiredCommandIds()
            .Where(id => FreeXRibbonCommandCatalog.TryGet(id, out _) && !registered.Contains(id))
            .Order(StringComparer.Ordinal)
            .ToArray();

        missing.Should().BeEmpty("WPF wires these ribbon commands but the shipping Avalonia registry omits them");
    }
}
