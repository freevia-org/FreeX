namespace Free.Shared.AppServices;

/// <summary>
/// Removes arguments that macOS itself adds or forwards to a Cocoa process so they are not taken
/// for document paths: the legacy Finder process serial number (<c>-psn_0_12345</c>) and
/// user-defaults overrides such as <c>-AppleLanguages (de-DE)</c> or <c>-NSDocumentRevisionsDebugMode YES</c>,
/// which come as a <c>-Key value</c> pair. App Review and Xcode launch apps with the latter.
/// </summary>
public static class PlatformLaunchArguments
{
    public static string[] RemoveSystemArguments(IReadOnlyList<string> arguments, bool isMacOS)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!isMacOS)
            return arguments.ToArray();

        var kept = new List<string>(arguments.Count);
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.StartsWith("-psn_", StringComparison.Ordinal))
                continue;

            if (IsUserDefaultsKey(argument))
            {
                // Skip the value too, unless the next token is itself another option.
                if (i + 1 < arguments.Count && !arguments[i + 1].StartsWith('-'))
                    i++;
                continue;
            }

            kept.Add(argument);
        }

        return kept.ToArray();
    }

    private static bool IsUserDefaultsKey(string argument) =>
        HasDefaultsPrefix(argument, "-Apple") || HasDefaultsPrefix(argument, "-NS");

    // "-AppleLanguages" or "-NSQuitAlwaysKeepsWindows", but not a file named "-Applesauce.csv".
    private static bool HasDefaultsPrefix(string argument, string prefix) =>
        argument.Length > prefix.Length &&
        argument.StartsWith(prefix, StringComparison.Ordinal) &&
        char.IsUpper(argument[prefix.Length]) &&
        argument.AsSpan(1).IndexOfAny(['.', '/', '\\']) < 0;
}
