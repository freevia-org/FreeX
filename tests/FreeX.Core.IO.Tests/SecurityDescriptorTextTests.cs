using System.Security.AccessControl;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The conversion of listed users (Allow Users to Edit Ranges) between a binary security
/// descriptor (.xls, .xlsb) and SDDL text (.xlsx) used off Windows. On Windows it is checked
/// against Windows' own conversion, in both directions.
/// </summary>
public sealed class SecurityDescriptorTextTests
{
    // Excel's descriptor for a range only Everyone may edit, from an .xlsb Excel 365 saved.
    private static readonly byte[] ExcelEveryone = Convert.FromHexString(
        "01000480300000003C000000000000001400000002001C00010000000000140001000000010100000000000100000000010100000000000100000000010100000000000100000000");

    public static TheoryData<string> Descriptors() =>
    [
        "O:WDG:WDD:(A;;CC;;;WD)",
        "O:WDG:WDD:(A;;CC;;;BA)",
        "O:WDG:WDD:(A;;CC;;;S-1-5-21-1004336348-1177238915-682003330-1001)(D;;CC;;;S-1-5-21-1004336348-1177238915-682003330-1002)",
        "O:S-1-5-21-11-22-33-500G:S-1-5-21-11-22-33-513D:P(A;OICI;FA;;;SY)(A;;0x1200a9;;;AU)(D;NP;CCDCLC;;;BG)",
        "O:BAG:SYD:AI(A;ID;GA;;;SY)(A;OICIIO;GXGR;;;BU)",
        "O:WDG:WDD:",
        "O:WDG:WDD:NO_ACCESS_CONTROL",
        "O:BAG:BAD:(A;;KA;;;BA)S:(AU;SAFA;CC;;;WD)",
        "O:WDG:WDD:(A;;CCDCLCSWRP;;;WD)(A;;SDRC;;;WD)(A;;FR;;;WD)(A;;KR;;;WD)(A;;CCSDRCWDWOGA;;;WD)(A;;0x1f01fe;;;WD)",
    ];

    [Fact]
    public void ExcelsDescriptor_ReadsAsItsSddl_AndIsWrittenBackByteForByte()
    {
        SecurityDescriptorText.ToSddl(ExcelEveryone).Should().Be("O:WDG:WDD:(A;;CC;;;WD)");
        SecurityDescriptorText.FromSddl("O:WDG:WDD:(A;;CC;;;WD)").Should().Equal(ExcelEveryone);
    }

    [Theory]
    [MemberData(nameof(Descriptors))]
    public void Sddl_RoundTripsThroughTheBinaryForm(string sddl)
    {
        var binary = SecurityDescriptorText.FromSddl(sddl);

        binary.Should().NotBeNull();
        SecurityDescriptorText.ToSddl(binary!).Should().Be(sddl);
    }

    [Theory]
    [MemberData(nameof(Descriptors))]
    public void TheConversion_MatchesWindows(string sddl)
    {
        if (!OperatingSystem.IsWindows())
            return; // the check is against Windows' own conversion
        var windows = new RawSecurityDescriptor(sddl);
        var windowsBinary = new byte[windows.BinaryLength];
        windows.GetBinaryForm(windowsBinary, 0);

        SecurityDescriptorText.ToSddl(windowsBinary).Should().Be(windows.GetSddlForm(AccessControlSections.All));
        new RawSecurityDescriptor(SecurityDescriptorText.FromSddl(sddl)!, 0).GetSddlForm(AccessControlSections.All)
            .Should().Be(windows.GetSddlForm(AccessControlSections.All));
    }

    [Theory]
    [InlineData("")]
    [InlineData("X:WD")]
    [InlineData("O:WDG:WDD:(A;;CC;;;NOT-A-SID)")]
    [InlineData("O:WDG:WDD:(OA;;CC;bf967aba-0de6-11d0-a285-00aa003049e2;;WD)")]
    [InlineData("O:WDG:WDD:(A;;CC;;;WD")]
    public void TextItCannotRead_ConvertsToNull(string sddl) =>
        SecurityDescriptorText.FromSddl(sddl).Should().BeNull();

    [Fact]
    public void ABinaryItCannotRead_ConvertsToNull()
    {
        SecurityDescriptorText.ToSddl([1, 0]).Should().BeNull();
        var truncated = ExcelEveryone[..^4];
        SecurityDescriptorText.ToSddl(truncated).Should().BeNull();
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    public void MalformedOffsets_AreNotConverted(int field)
    {
        // The owner, group and DACL offsets; one near int.MaxValue wraps a bounds check, and a file
        // may hold any value there.
        foreach (var offset in new[] { int.MaxValue - 3, int.MaxValue, int.MinValue, ExcelEveryone.Length - 1 })
        {
            var binary = (byte[])ExcelEveryone.Clone();
            BitConverter.GetBytes(offset).CopyTo(binary, field);
            SecurityDescriptorText.ToSddl(binary).Should().BeNull();
        }
    }

    [Fact]
    public void TruncatedDescriptors_AreNotConverted()
    {
        for (var length = 0; length < ExcelEveryone.Length; length++)
            FluentActions.Invoking(() => SecurityDescriptorText.ToSddl(ExcelEveryone[..length])).Should().NotThrow();
    }
}
