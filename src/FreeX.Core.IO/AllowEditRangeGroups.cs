using System.Security.AccessControl;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// One range of Excel's Allow Users to Edit Ranges as a file holds it: a title, its areas, its
/// password and the users who may edit it without the password.
/// </summary>
internal sealed record AllowEditRangeGroup(string Title, IReadOnlyList<GridRange> Areas, string? Password, AllowEditRangeInfo? Info);

/// <summary>
/// Turns the sheet's editable areas back into the ranges a file holds. Areas with the same title,
/// password and users are one range, as they were in the file they came from, so a range of two
/// areas stays one after a row insert. Titles are unique on a sheet: an area without a title, or
/// whose title another range already has, gets the next free generated one.
/// </summary>
internal static class AllowEditRangeGroups
{
    public static IReadOnlyList<AllowEditRangeGroup> For(Sheet sheet, string generatedPrefix)
    {
        var groups = new List<(string? Title, List<GridRange> Areas, string? Password, AllowEditRangeInfo? Info)>();
        foreach (var range in sheet.AllowEditRanges.Distinct())
        {
            var password = sheet.AllowEditRangePasswords.GetValueOrDefault(range) is { Length: > 0 } stored ? stored : null;
            var info = sheet.AllowEditRangeInfo.GetValueOrDefault(range);
            var title = info?.Title is { Length: > 0 } named ? named : null;
            var index = title is null
                ? -1
                : groups.FindIndex(group =>
                    string.Equals(group.Title, title, StringComparison.OrdinalIgnoreCase) &&
                    group.Password == password &&
                    (group.Info?.UsersKey ?? "") == (info?.UsersKey ?? ""));
            if (index >= 0)
                groups[index].Areas.Add(range);
            else
                groups.Add((title, [range], password, info));
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var titles = new string?[groups.Count];
        for (var index = 0; index < groups.Count; index++)
        {
            if (groups[index].Title is { } title && used.Add(title))
                titles[index] = title;
        }

        var next = 1;
        var result = new List<AllowEditRangeGroup>(groups.Count);
        for (var index = 0; index < groups.Count; index++)
        {
            var title = titles[index];
            if (title is null)
            {
                while (!used.Add($"{generatedPrefix}{next}"))
                    next++;
                title = $"{generatedPrefix}{next}";
            }
            result.Add(new AllowEditRangeGroup(title, groups[index].Areas, groups[index].Password, groups[index].Info));
        }
        return result;
    }

    /// <summary>The listed users as SDDL text, for .xlsx, or null when there are none or they cannot be converted.</summary>
    public static string? UsersSddl(AllowEditRangeInfo? info)
    {
        if (info is null || !info.HasUsers)
            return null;
        if (!string.IsNullOrEmpty(info.UsersSddl))
            return info.UsersSddl;
        return SddlFromBinary(info.UsersBinary!);
    }

    /// <summary>
    /// A binary security descriptor as SDDL text, or null when it cannot be converted. Off Windows
    /// the conversion is <see cref="SecurityDescriptorText"/>'s, which covers the descriptors Excel
    /// stores for listed users.
    /// </summary>
    public static string? SddlFromBinary(byte[] binary)
    {
        if (binary.Length == 0)
            return null;
        if (!OperatingSystem.IsWindows())
            return SecurityDescriptorText.ToSddl(binary);
        try
        {
            return new RawSecurityDescriptor(binary, 0).GetSddlForm(AccessControlSections.All);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The listed users as a binary security descriptor, for .xls and .xlsb, or null when there are none or they cannot be converted.</summary>
    public static byte[]? UsersBinary(AllowEditRangeInfo? info)
    {
        if (info is null || !info.HasUsers)
            return null;
        if (info.UsersBinary is { Length: > 0 } binary)
            return binary;
        return BinaryFromSddl(info.UsersSddl!);
    }

    /// <summary>SDDL text as a binary security descriptor, or null when it cannot be converted (see <see cref="SddlFromBinary"/>).</summary>
    public static byte[]? BinaryFromSddl(string sddl)
    {
        if (string.IsNullOrEmpty(sddl))
            return null;
        if (!OperatingSystem.IsWindows())
            return SecurityDescriptorText.FromSddl(sddl);
        try
        {
            var descriptor = new RawSecurityDescriptor(sddl);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            return bytes;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a range must be left out of a file because its listed users cannot be written:
    /// without them a range with no password of its own would open to everyone. Its cells then
    /// stay locked by the sheet's protection.
    /// </summary>
    public static bool UsersCannotBeKept(AllowEditRangeGroup group, bool binary) =>
        group.Info is { HasUsers: true } &&
        (binary ? UsersBinary(group.Info) is null : UsersSddl(group.Info) is null) &&
        group.Password is null;
}
