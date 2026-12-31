namespace FreeX.Core.Model;

/// <summary>
/// What a file says about one area of <see cref="Sheet.AllowEditRanges"/> besides its cells and
/// password: the title of the range it belongs to, and the users who may edit it without the
/// password. Excel keeps those users as a Windows security descriptor, as SDDL text in .xlsx and
/// in binary form in .xls and .xlsb; FreeX keeps whichever form it read, unchanged. Areas with the
/// same title are one range in the file.
/// </summary>
public sealed record AllowEditRangeInfo(string? Title, string? UsersSddl = null, byte[]? UsersBinary = null)
{
    /// <summary>Whether the range lists users who may edit it without its password.</summary>
    public bool HasUsers => !string.IsNullOrEmpty(UsersSddl) || UsersBinary is { Length: > 0 };

    /// <summary>The users, in a form that compares by value.</summary>
    public string UsersKey => UsersSddl ?? (UsersBinary is { Length: > 0 } binary ? Convert.ToHexString(binary) : "");
}
