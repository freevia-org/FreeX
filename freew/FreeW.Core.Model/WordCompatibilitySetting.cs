namespace FreeW.Core.Model;

/// <summary>Named w:compatSetting attributes, retained without interpreting other vendors' settings.</summary>
public sealed record WordCompatibilitySetting(string? Name, string? Uri, string? Value)
{
    public const string WordUri = "http://schemas.microsoft.com/office/word";

    public bool IsWordSetting(string name) => Name == name && Uri == WordUri;

    // Older inputs may omit the URI on the compatibility mode setting.
    public bool IsCompatibilityMode => Name == "compatibilityMode" && (Uri is null || Uri == WordUri);
}
