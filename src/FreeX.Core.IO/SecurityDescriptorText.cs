using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace FreeX.Core.IO;

/// <summary>
/// Converts between a self-relative Windows security descriptor and its SDDL text without the
/// Windows API, for macOS and Linux, where <c>RawSecurityDescriptor</c>'s SDDL conversion is not
/// available. It covers what Excel stores for Allow Users to Edit Ranges: an owner, a group and a
/// DACL of access-allowed and access-denied entries, plus the SACL of the same entry kinds. Text
/// follows the Windows form (well-known SID and rights aliases), so what it writes reads the same
/// on Windows. Anything else converts to null, and the range is then handled as it is today when
/// its users cannot be converted.
/// </summary>
internal static class SecurityDescriptorText
{
    private const ushort DaclPresent = 0x0004;
    private const ushort SaclPresent = 0x0010;
    private const ushort SelfRelative = 0x8000;

    // SDDL control flags of a DACL (D:) and SACL (S:), in the order Windows writes them.
    private static readonly (string Text, ushort Dacl, ushort Sacl)[] ControlFlags =
    [
        ("P", 0x1000, 0x2000),
        ("AR", 0x0100, 0x0200),
        ("AI", 0x0400, 0x0800),
    ];

    private static readonly (string Text, byte Type)[] AceTypes =
    [
        ("A", 0x00),
        ("D", 0x01),
        ("AU", 0x02),
        ("AL", 0x03),
    ];

    private static readonly (string Text, byte Flag)[] AceFlags =
    [
        ("OI", 0x01),
        ("CI", 0x02),
        ("NP", 0x04),
        ("IO", 0x08),
        ("ID", 0x10),
        ("SA", 0x40),
        ("FA", 0x80),
    ];

    // Whole masks Windows writes as one alias, then the single rights it writes them from.
    private static readonly (string Text, uint Mask)[] WholeRights =
    [
        ("FA", 0x001F01FF),
        ("FR", 0x00120089),
        ("FW", 0x00120116),
        ("FX", 0x001200A0),
        ("KA", 0x000F003F),
        ("KR", 0x00020019),
        ("KW", 0x00020006),
    ];

    private static readonly (string Text, uint Mask)[] SingleRights =
    [
        ("CC", 0x00000001),
        ("DC", 0x00000002),
        ("LC", 0x00000004),
        ("SW", 0x00000008),
        ("RP", 0x00000010),
        ("WP", 0x00000020),
        ("DT", 0x00000040),
        ("LO", 0x00000080),
        ("CR", 0x00000100),
        ("SD", 0x00010000),
        ("RC", 0x00020000),
        ("WD", 0x00040000),
        ("WO", 0x00080000),
        ("GA", 0x10000000),
        ("GX", 0x20000000),
        ("GW", 0x40000000),
        ("GR", 0x80000000),
    ];

    // Well-known SIDs Windows writes as aliases. Aliases relative to a machine's or a domain's
    // SID (LA, DA, DU and the like) cannot be known here: such SIDs are written in full.
    private static readonly (string Alias, string Sid)[] SidAliases =
    [
        ("WD", "S-1-1-0"),
        ("CO", "S-1-3-0"),
        ("CG", "S-1-3-1"),
        ("OW", "S-1-3-4"),
        ("NU", "S-1-5-2"),
        ("IU", "S-1-5-4"),
        ("SU", "S-1-5-6"),
        ("AN", "S-1-5-7"),
        ("ED", "S-1-5-9"),
        ("PS", "S-1-5-10"),
        ("AU", "S-1-5-11"),
        ("RC", "S-1-5-12"),
        ("SY", "S-1-5-18"),
        ("LS", "S-1-5-19"),
        ("NS", "S-1-5-20"),
        ("WR", "S-1-5-33"),
        ("BA", "S-1-5-32-544"),
        ("BU", "S-1-5-32-545"),
        ("BG", "S-1-5-32-546"),
        ("PU", "S-1-5-32-547"),
        ("AO", "S-1-5-32-548"),
        ("SO", "S-1-5-32-549"),
        ("PO", "S-1-5-32-550"),
        ("BO", "S-1-5-32-551"),
        ("RE", "S-1-5-32-552"),
        ("RU", "S-1-5-32-554"),
        ("RD", "S-1-5-32-555"),
        ("NO", "S-1-5-32-556"),
        ("MU", "S-1-5-32-558"),
        ("LU", "S-1-5-32-559"),
        ("IS", "S-1-5-32-568"),
        ("CY", "S-1-5-32-569"),
        ("ER", "S-1-5-32-573"),
        ("HA", "S-1-5-32-578"),
        ("RM", "S-1-5-32-580"),
        ("AC", "S-1-15-2-1"),
        ("LW", "S-1-16-4096"),
        ("ME", "S-1-16-8192"),
        ("MP", "S-1-16-8448"),
        ("HI", "S-1-16-12288"),
        ("SI", "S-1-16-16384"),
    ];

    /// <summary>The SDDL text of a self-relative security descriptor, or null when it is not one this class reads.</summary>
    public static string? ToSddl(byte[] binary)
    {
        try
        {
            return ReadSddl(binary);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // A malformed descriptor from a file (an offset past the end, one that overflows) is
            // not converted, like any other this class cannot read.
            return null;
        }
    }

    /// <summary>A self-relative security descriptor for SDDL text, or null when the text is not one this class reads.</summary>
    public static byte[]? FromSddl(string sddl)
    {
        try
        {
            return WriteBinary(sddl);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // A malformed descriptor from a file (an offset past the end, one that overflows) is
            // not converted, like any other this class cannot read.
            return null;
        }
    }

    private static string ReadSddl(byte[] binary)
    {
        if (binary.Length < 20 || binary[0] != 1)
            throw new FormatException();
        var span = binary.AsSpan();
        var control = BinaryPrimitives.ReadUInt16LittleEndian(span[2..]);
        if ((control & SelfRelative) == 0)
            throw new FormatException();
        var owner = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
        var group = BinaryPrimitives.ReadInt32LittleEndian(span[8..]);
        var sacl = BinaryPrimitives.ReadInt32LittleEndian(span[12..]);
        var dacl = BinaryPrimitives.ReadInt32LittleEndian(span[16..]);

        var text = new StringBuilder();
        if (owner != 0)
            text.Append("O:").Append(SidText(ReadSid(binary, owner, out _)));
        if (group != 0)
            text.Append("G:").Append(SidText(ReadSid(binary, group, out _)));
        if ((control & DaclPresent) != 0)
            AppendAcl(text, "D:", binary, dacl, control, sacl: false);
        if ((control & SaclPresent) != 0)
            AppendAcl(text, "S:", binary, sacl, control, sacl: true);
        return text.ToString();
    }

    private static void AppendAcl(StringBuilder text, string prefix, byte[] binary, int offset, ushort control, bool sacl)
    {
        text.Append(prefix);
        foreach (var (flag, daclBit, saclBit) in ControlFlags)
        {
            if ((control & (sacl ? saclBit : daclBit)) != 0)
                text.Append(flag);
        }
        if (offset == 0)
        {
            text.Append("NO_ACCESS_CONTROL");
            return;
        }
        if (offset < 0 || offset + 8 > binary.Length)
            throw new FormatException();
        var span = binary.AsSpan(offset);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        var position = offset + 8;
        for (var index = 0; index < count; index++)
        {
            if (position + 8 > binary.Length)
                throw new FormatException();
            var type = binary[position];
            var flags = binary[position + 1];
            var size = BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(position + 2));
            var mask = BinaryPrimitives.ReadUInt32LittleEndian(binary.AsSpan(position + 4));
            var typeText = AceTypes.FirstOrDefault(item => item.Type == type).Text
                ?? throw new FormatException();
            var sid = ReadSid(binary, position + 8, out var sidLength);
            if (size < 8 + sidLength || position + size > binary.Length)
                throw new FormatException();
            text.Append('(').Append(typeText).Append(';');
            foreach (var (flagText, bit) in AceFlags)
            {
                if ((flags & bit) != 0)
                    text.Append(flagText);
            }
            if ((flags & ~AceFlags.Aggregate(0, (all, item) => all | item.Flag)) != 0)
                throw new FormatException();
            text.Append(';').Append(RightsText(mask)).Append(";;;").Append(SidText(sid)).Append(')');
            position += size;
        }
    }

    private static string RightsText(uint mask)
    {
        foreach (var (text, whole) in WholeRights)
        {
            if (mask == whole)
                return text;
        }
        var result = new StringBuilder();
        var left = mask;
        foreach (var (text, bit) in SingleRights)
        {
            if ((left & bit) != 0)
            {
                result.Append(text);
                left &= ~bit;
            }
        }
        return left == 0 && mask != 0
            ? result.ToString()
            : "0x" + mask.ToString("x", CultureInfo.InvariantCulture);
    }

    private static string ReadSid(byte[] binary, int offset, out int length)
    {
        if (offset < 0 || offset + 8 > binary.Length || binary[offset] != 1)
            throw new FormatException();
        var subCount = binary[offset + 1];
        length = 8 + 4 * subCount;
        if (subCount > 15 || offset + length > binary.Length)
            throw new FormatException();
        ulong authority = 0;
        for (var index = 0; index < 6; index++)
            authority = (authority << 8) | binary[offset + 2 + index];
        var text = new StringBuilder("S-1-");
        text.Append(authority < 0x1_0000_0000UL
            ? authority.ToString(CultureInfo.InvariantCulture)
            : "0x" + authority.ToString("X12", CultureInfo.InvariantCulture));
        for (var index = 0; index < subCount; index++)
            text.Append('-').Append(BinaryPrimitives.ReadUInt32LittleEndian(binary.AsSpan(offset + 8 + 4 * index)).ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    private static string SidText(string sid) =>
        SidAliases.FirstOrDefault(item => item.Sid == sid).Alias ?? sid;

    private static byte[] WriteBinary(string sddl)
    {
        if (sddl.Length == 0)
            throw new FormatException();
        byte[]? owner = null, group = null, dacl = null, sacl = null;
        ushort control = SelfRelative;
        var position = 0;
        while (position < sddl.Length)
        {
            if (position + 2 > sddl.Length || sddl[position + 1] != ':')
                throw new FormatException();
            var part = sddl[position];
            position += 2;
            var end = NextPart(sddl, position);
            var body = sddl[position..end];
            position = end;
            switch (part)
            {
                case 'O' when owner is null:
                    owner = SidBinary(body);
                    break;
                case 'G' when group is null:
                    group = SidBinary(body);
                    break;
                case 'D' when dacl is null:
                    control |= DaclPresent;
                    dacl = AclBinary(body, ref control, sacl: false) ?? [];
                    break;
                case 'S' when sacl is null:
                    control |= SaclPresent;
                    sacl = AclBinary(body, ref control, sacl: true) ?? [];
                    break;
                default:
                    throw new FormatException();
            }
        }

        // Header, then the SACL, the DACL, the owner and the group, as Excel lays them out.
        using var stream = new MemoryStream();
        var header = new byte[20];
        header[0] = 1;
        stream.Write(header);
        int Place(byte[]? part)
        {
            if (part is not { Length: > 0 })
                return 0;
            var at = (int)stream.Position;
            stream.Write(part);
            return at;
        }
        var saclAt = Place(sacl);
        var daclAt = Place(dacl);
        var ownerAt = Place(owner);
        var groupAt = Place(group);
        var bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), control);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), ownerAt);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), groupAt);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), saclAt);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), daclAt);
        return bytes;
    }

    // Where the next "X:" part starts: outside parentheses, a letter of O, G, D or S followed by ':'.
    private static int NextPart(string sddl, int start)
    {
        var depth = 0;
        for (var index = start; index < sddl.Length; index++)
        {
            var character = sddl[index];
            if (character == '(')
                depth++;
            else if (character == ')')
                depth--;
            else if (depth == 0 && index + 1 < sddl.Length && sddl[index + 1] == ':' && character is 'O' or 'G' or 'D' or 'S' && index > start)
                return index;
        }
        return sddl.Length;
    }

    private static byte[]? AclBinary(string body, ref ushort control, bool sacl)
    {
        var open = body.IndexOf('(');
        var flags = open < 0 ? body : body[..open];
        if (flags.StartsWith("NO_ACCESS_CONTROL", StringComparison.Ordinal))
            return flags.Length == "NO_ACCESS_CONTROL".Length && open < 0 ? null : throw new FormatException();
        var rest = flags;
        while (rest.Length > 0)
        {
            var match = ControlFlags.FirstOrDefault(item => rest.StartsWith(item.Text, StringComparison.Ordinal));
            if (match.Text is null)
                throw new FormatException();
            control |= sacl ? match.Sacl : match.Dacl;
            rest = rest[match.Text.Length..];
        }

        var aces = new List<byte[]>();
        var position = open < 0 ? body.Length : open;
        while (position < body.Length)
        {
            if (body[position] != '(')
                throw new FormatException();
            var close = body.IndexOf(')', position);
            if (close < 0)
                throw new FormatException();
            aces.Add(AceBinary(body[(position + 1)..close]));
            position = close + 1;
        }

        var size = 8 + aces.Sum(ace => ace.Length);
        var acl = new byte[size];
        acl[0] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(acl.AsSpan(2), (ushort)size);
        BinaryPrimitives.WriteUInt16LittleEndian(acl.AsSpan(4), (ushort)aces.Count);
        var at = 8;
        foreach (var ace in aces)
        {
            ace.CopyTo(acl, at);
            at += ace.Length;
        }
        return acl;
    }

    private static byte[] AceBinary(string text)
    {
        var fields = text.Split(';');
        // Type; flags; rights; object type; inherited object type; account. Object entries are
        // not read.
        if (fields.Length != 6 || fields[3].Length > 0 || fields[4].Length > 0)
            throw new FormatException();
        var type = AceTypes.FirstOrDefault(item => item.Text == fields[0]);
        if (type.Text is null)
            throw new FormatException();
        byte flags = 0;
        var rest = fields[1];
        while (rest.Length > 0)
        {
            var match = AceFlags.FirstOrDefault(item => rest.StartsWith(item.Text, StringComparison.Ordinal));
            if (match.Text is null)
                throw new FormatException();
            flags |= match.Flag;
            rest = rest[2..];
        }
        var mask = RightsMask(fields[2]);
        var sid = SidBinary(fields[5]);
        var ace = new byte[8 + sid.Length];
        ace[0] = type.Type;
        ace[1] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(ace.AsSpan(2), (ushort)ace.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ace.AsSpan(4), mask);
        sid.CopyTo(ace, 8);
        return ace;
    }

    private static uint RightsMask(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)
                ? hex
                : throw new FormatException();
        if (text.Length > 0 && char.IsAsciiDigit(text[0]))
            return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new FormatException();
        uint mask = 0;
        for (var index = 0; index < text.Length; index += 2)
        {
            if (index + 2 > text.Length)
                throw new FormatException();
            var alias = text.Substring(index, 2);
            var match = WholeRights.Concat(SingleRights).FirstOrDefault(item => item.Text == alias);
            mask |= match.Text is null ? throw new FormatException() : match.Mask;
        }
        return mask;
    }

    private static byte[] SidBinary(string text)
    {
        var sid = SidAliases.FirstOrDefault(item => item.Alias == text).Sid ?? text;
        var parts = sid.Split('-');
        if (parts.Length < 3 || parts[0] != "S" || parts[1] != "1" || parts.Length - 3 > 15)
            throw new FormatException();
        ulong authority;
        if (parts[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(parts[2].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out authority))
                throw new FormatException();
        }
        else if (!ulong.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out authority))
            throw new FormatException();
        if (authority >= 1UL << 48)
            throw new FormatException();
        var binary = new byte[8 + 4 * (parts.Length - 3)];
        binary[0] = 1;
        binary[1] = (byte)(parts.Length - 3);
        for (var index = 0; index < 6; index++)
            binary[2 + index] = (byte)(authority >> (8 * (5 - index)));
        for (var index = 3; index < parts.Length; index++)
        {
            if (!uint.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var sub))
                throw new FormatException();
            BinaryPrimitives.WriteUInt32LittleEndian(binary.AsSpan(8 + 4 * (index - 3)), sub);
        }
        return binary;
    }
}
