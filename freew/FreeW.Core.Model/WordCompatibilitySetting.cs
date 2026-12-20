namespace FreeW.Core.Model;

/// <summary>Named w:compatSetting attributes, retained without interpreting other vendors' settings.</summary>
public sealed record WordCompatibilitySetting(string? Name, string? Uri, string? Value)
{
    public const string WordUri = "http://schemas.microsoft.com/office/word";

    public bool IsWordSetting(string name) => Name == name && Uri == WordUri;
}
