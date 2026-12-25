using System.Diagnostics.CodeAnalysis;
using System.Text;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.Separators;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Turns saved lists into short text codes and back, so players can share a mod list and its load order, e.g. on Discord.
/// Everything about the format lives here, and old codes keep working.
///
/// Format EML1: the prefix, then Base64url (no padding) of these bytes:
///   name length (varint), name (UTF-8, at most 100 bytes)
///   core package Workshop ID (varint, 0 = vanilla)
///   entry count (varint)
///   per entry: 0 followed by a DLC's App ID (varint), or the zigzag delta from the previous Workshop ID (varint)
///   any number of sections: tag (varint), length in bytes (varint), contents
///   CRC-16 of everything above (2 bytes, big-endian)
/// A delta is never 0, since a list can't contain the same mod twice in a row, so 0 is free to mark DLCs.
/// Local mods without a Workshop ID can't be shared and are left out.
///
/// Sections hold everything beyond the mods. A reader skips tags it doesn't know, so a new kind of section keeps the EML2 prefix
/// and older versions still import the mods. Only a change to the parts above needs a new prefix.
///   Tag 1, separators: count (varint), then per separator:
///     position (varint, the number of the code's mods above it, as the difference from the previous separator's)
///     title length (varint), title (UTF-8, at most 50 bytes)
///     color (1 byte, an index into SeparatorColors.Presets)
///   Tag 2, auto ordering: 1 byte, 1 if the game's auto ordering was on when the list was saved, 0 if it was off. Left out if the list doesn't say
/// </summary>
public static class ShareCode
{
    public const string Prefix = "EML1:";
    private const string PrefixStart = "EML";

    private const ulong SeparatorsTag = 1;
    private const ulong AutoOrderTag = 2;

    // Limits that keep a malformed or malicious code from making the game do absurd amounts of work
    private const int MaxNameBytes = 100;
    private const int MaxSeparatorBytes = 100;
    private const int MaxEntries = 10_000;
    private const int MaxSeparators = 1_000;
    private const int MaxCodeLength = 100_000;

    /// <summary>
    /// The encoded string itself and information about mods, seperators etc that couldn't be encoded (Probably because they aren't available on the workshop)
    /// </summary>
    public sealed record EncodeResult(string Code, int SkippedMods, bool SkippedCore, int SkippedSeparators);

    // ENCODING //
    public static EncodeResult Encode(SavedList list)
    {
        using MemoryStream payload = new();

        WriteString(payload, list.Name, MaxNameBytes);

        // CORE PACKAGE //
        bool skippedCore = false;
        ulong coreId = 0;
        if (list.Snapshot.Core.Source != ModListEntrySource.Vanilla)
        {
            if (GetWorkshopId(list, list.Snapshot.Core) is ulong workshopId)
            {
                coreId = workshopId;
            }
            else
            {
                skippedCore = true;
            }
        }
        WriteVarint(payload, coreId);

        // MODS //

        List<(bool IsDlc, ulong Value)> entries = [];

        // The separator key of each mod in the code
        List<string> entryKeys = [];
        Dictionary<string, string> keyAliases = new(StringComparer.OrdinalIgnoreCase);
        int skippedMods = 0;
        foreach (ModListEntry entry in list.Snapshot.Mods)
        {
            if (GetDlcAppId(list, entry) is uint appId)
            {
                entries.Add((true, appId));
                entryKeys.Add(LocalKey(entry.Name));
            }
            else if (GetWorkshopId(list, entry) is ulong workshopId)
            {
                entries.Add((false, workshopId));
                entryKeys.Add(WorkshopKey(workshopId));
                // A local copy of a Workshop mod may be saved under its name
                if (entry.Source == ModListEntrySource.Local)
                {
                    keyAliases.TryAdd(LocalKey(entry.Name), WorkshopKey(workshopId));
                }
            }
            else
            {
                skippedMods++;
            }
        }

        WriteVarint(payload, (ulong)entries.Count);
        ulong previousId = 0;
        foreach ((bool isDlc, ulong value) in entries)
        {
            if (isDlc)
            {
                WriteVarint(payload, 0);
                WriteVarint(payload, value);
                continue;
            }
            WriteVarint(payload, ZigZagEncode((long)value - (long)previousId));
            previousId = value;
        }

        // SECTIONS //

        int skippedSeparators = 0;
        if (list.Extras.Get<SeparatorsExtra>() is { Layout.Separators.Count: > 0 } separatorsExtra)
        {
            using MemoryStream section = new();
            skippedSeparators = WriteSeparators(section, separatorsExtra.Layout, entryKeys, keyAliases);
            WriteSection(payload, SeparatorsTag, section);
        }
        if (list.Extras.Get<AutoOrderExtra>() is { } autoOrderExtra)
        {
            using MemoryStream section = new();
            section.WriteByte(autoOrderExtra.Enabled ? (byte)1 : (byte)0);
            WriteSection(payload, AutoOrderTag, section);
        }

        // CHECKSUM //

        ushort checksum = Crc16(payload.GetBuffer().AsSpan(0, (int)payload.Length));
        payload.WriteByte((byte)(checksum >> 8));
        payload.WriteByte((byte)checksum);

        return new EncodeResult(Prefix + ToBase64Url(payload.ToArray()), skippedMods, skippedCore, skippedSeparators);
    }

    /// <summary>
    /// Writes the separators in the order they'd show above the codes mods and returns the number of separators that were skipped
    /// </summary>
    
    private static int WriteSeparators(Stream section, SeparatorLayout savedLayout, List<string> entryKeys, Dictionary<string, string> keyAliases)
    {
        HashSet<string> codeKeys = new(entryKeys, StringComparer.OrdinalIgnoreCase);
        string ToCodeKey(string key) => keyAliases.GetValueOrDefault(key, key);

        // A copy with the code's keys, so the saved layout isn't changed
        SeparatorLayout layout = new();
        int skipped = 0;
        foreach (Separator saved in savedLayout.Separators)
        {
            List<string> members = saved.Members.Select(ToCodeKey).ToList();
            if (members.Count > 0 && !members.Any(codeKeys.Contains))
            {
                skipped++;
                continue;
            }
            Separator separator = new(saved.Title)
            {
                AfterKey = saved.AfterKey is { } afterKey ? ToCodeKey(afterKey) : null,
                ColorIndex = saved.ColorIndex
            };
            separator.Members.AddRange(members);
            layout.Separators.Add(separator);
        }

        WriteVarint(section, (ulong)layout.Separators.Count);
        int modsAbove = 0;
        int previousPosition = 0;
        foreach (LayoutRow row in layout.Arrange(entryKeys))
        {
            if (row.Separator is not { } separator)
            {
                modsAbove++;
                continue;
            }
            WriteVarint(section, (ulong)(modsAbove - previousPosition));
            previousPosition = modsAbove;
            WriteString(section, separator.Title, MaxSeparatorBytes);
            section.WriteByte(separator.ColorIndex);
        }
        return skipped;
    }

    private static void WriteSection(Stream payload, ulong tag, MemoryStream section)
    {
        WriteVarint(payload, tag);
        WriteVarint(payload, (ulong)section.Length);
        payload.Write(section.GetBuffer().AsSpan(0, (int)section.Length));
    }

    // DECODING //
    public static bool IsValid(string text) => TryDecode(text, out _, out _);

    /// <summary>
    /// Returns true if the code is valid 
    /// </summary>
    
    public static bool TryDecode(string text, [NotNullWhen(true)] out SavedList? list, [NotNullWhen(false)] out string? error)
    {
        list = null;

        // Chat apps can wrap long codes over several lines
        string code = string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
        if (code.Length > MaxCodeLength)
        {
            error = "This code is too long to be a mod list code.";
            return false;
        }
        if (!code.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = code.StartsWith(PrefixStart, StringComparison.Ordinal) && code.Contains(':')
                ? "This code was made with a newer version of Enhanced Mod List. Update the mod to import it."
                : "This isn't an Enhanced Mod List code.";
            return false;
        }

        if (FromBase64Url(code[Prefix.Length..]) is not { Length: >= 2 } bytes)
        {
            error = "This code is damaged. Make sure you copied all of it.";
            return false;
        }

        int payloadLength = bytes.Length - 2;
        ushort expectedChecksum = (ushort)((bytes[payloadLength] << 8) | bytes[payloadLength + 1]);
        if (Crc16(bytes.AsSpan(0, payloadLength)) != expectedChecksum)
        {
            error = "This code is incomplete or damaged. Make sure you copied all of it.";
            return false;
        }

        try
        {
            list = Read(bytes, payloadLength);
            error = null;
            return true;
        }
        catch (FormatException exception)
        {
            error = $"This code is damaged ({exception.Message}).";
            return false;
        }
    }

    private static SavedList Read(byte[] bytes, int payloadLength)
    {
        int position = 0;

        string name = ReadString(bytes, payloadLength, ref position, MaxNameBytes);

        ModListExtras extras = new();

        // CORE PACKAGE //

        ulong coreId = ReadVarint(bytes, payloadLength, ref position);
        ModListEntry core = coreId == 0 ? new ModListEntry(ModListEntrySource.Vanilla, "Vanilla", 0) : NewWorkshopEntry(coreId);
        if (coreId != 0)
        {
            extras.Set(new CorePackageExtra { Core = core });
        }

        // MODS //

        int entryCount = (int)ReadVarint(bytes, payloadLength, ref position, maxValue: MaxEntries);
        List<ModListEntry> mods = new(entryCount);

        // The separator key of each mod
        List<string> entryKeys = new(entryCount);
        RequiredDlcsExtra dlcs = new();
        long previousId = 0;
        for (int index = 0; index < entryCount; index++)
        {
            ulong value = ReadVarint(bytes, payloadLength, ref position);
            if (value == 0)
            {
                uint appId = (uint)ReadVarint(bytes, payloadLength, ref position, maxValue: uint.MaxValue);
                string dlcName = GetDlcName(appId);
                dlcs.AppIdsByName[dlcName] = appId;

                mods.Add(new ModListEntry(ModListEntrySource.Local, dlcName, 0));
                entryKeys.Add(LocalKey(dlcName));
                continue;
            }

            long workshopId = previousId + ZigZagDecode(value);
            if (workshopId <= 0)
            {
                throw new FormatException("a Workshop ID is out of range");
            }
            mods.Add(NewWorkshopEntry((ulong)workshopId));
            entryKeys.Add(WorkshopKey((ulong)workshopId));
            previousId = workshopId;
        }

        if (dlcs.AppIdsByName.Count > 0)
        {
            extras.Set(dlcs);
        }

        // SECTIONS //
        while (position < payloadLength)
        {
            ulong tag = ReadVarint(bytes, payloadLength, ref position);
            int sectionLength = (int)ReadVarint(bytes, payloadLength, ref position, maxValue: (ulong)(payloadLength - position));
            int sectionEnd = position + sectionLength;

            if (tag == SeparatorsTag)
            {
                extras.Set(new SeparatorsExtra { Layout = ReadSeparators(bytes, sectionEnd, ref position, entryKeys) });
                if (position != sectionEnd)
                {
                    throw new FormatException("the separators have unexpected data at the end");
                }
            }
            else if (tag == AutoOrderTag)
            {
                if (sectionLength != 1 || bytes[position] > 1)
                {
                    throw new FormatException("the auto ordering setting is invalid");
                }
                extras.Set(new AutoOrderExtra { Enabled = bytes[position] == 1 });
            }

            position = sectionEnd;
        }

        if (position != payloadLength)
        {
            throw new FormatException("there's unexpected data at the end");
        }

        return new SavedList(new ModListSnapshot(name, null, core, mods), extras);
    }

    /// <summary>
    /// Rebuilds the separators stored inside of a code and returns their layout
    /// </summary>
 
    private static SeparatorLayout ReadSeparators(byte[] bytes, int end, ref int position, List<string> entryKeys)
    {
        int separatorCount = (int)ReadVarint(bytes, end, ref position, maxValue: MaxSeparators);
        List<(int Position, Separator Separator)> separators = new(separatorCount);
        long separatorPosition = 0;
        for (int index = 0; index < separatorCount; index++)
        {
            separatorPosition += (long)ReadVarint(bytes, end, ref position, maxValue: (ulong)entryKeys.Count);
            if (separatorPosition > entryKeys.Count)
            {
                throw new FormatException("a separator is below the end of the list");
            }
            string title = ReadString(bytes, end, ref position, MaxSeparatorBytes);
            if (position >= end)
            {
                throw new FormatException("it ends too early");
            }
            byte colorIndex = bytes[position++];
            separators.Add(((int)separatorPosition, new Separator(title.Length > 0 ? title : "Separator") { ColorIndex = colorIndex }));
        }

        SeparatorLayout layout = new();
        for (int index = 0; index < separators.Count; index++)
        {
            (int start, Separator separator) = separators[index];
            int next = index + 1 < separators.Count ? separators[index + 1].Position : entryKeys.Count;
            separator.Members.AddRange(entryKeys.GetRange(start, next - start));
            separator.AfterKey = start > 0 ? entryKeys[start - 1] : null;
            layout.Separators.Add(separator);
        }
        return layout;
    }

    // MOD LOOKUPS //

    // Separator keys
    private static string WorkshopKey(ulong workshopId) => $"workshop:{workshopId}";

    private static string LocalKey(string name) => $"local:{name}";

    /// <summary>
    /// Creates a workshop entry named after the installed mod or after its id if it isn't installed
    /// </summary>

    private static ModListEntry NewWorkshopEntry(ulong workshopId)
    {
        ModListEntry entry = new(ModListEntrySource.Workshop, "", workshopId);
        return entry with { Name = entry.Resolve()?.Name ?? $"Workshop item {workshopId}" };
    }

    private static string GetDlcName(uint appId) => ContentPackageManager.DlcPackages.FirstOrDefault(package => package.SteamDlcAppId.TryUnwrap(out Steamworks.AppId dlcAppId) && dlcAppId.Value == appId)?.Name ?? $"DLC {appId}";

    /// <summary>
    /// Returns the entrys workshop id or null if none is given
    /// </summary>

    private static ulong? GetWorkshopId(SavedList list, ModListEntry entry)
    {
        if (entry.Source == ModListEntrySource.Workshop && entry.WorkshopId != 0)
        {
            return entry.WorkshopId;
        }
        if (entry.Source != ModListEntrySource.Local)
        {
            return null;
        }
        if (entry.Resolve() is { } package && package.TryExtractSteamWorkshopId(out SteamWorkshopId? workshopId))
        {
            return workshopId.Value;
        }
        return list.Extras.Get<LocalWorkshopIdsExtra>() is { } localIds && localIds.IdsByName.TryGetValue(entry.Name, out ulong savedId) ? savedId : null;
    }

    /// <summary>
    /// Returns the entrys dlc id or null if it isn't a dlc
    /// </summary>
    private static uint? GetDlcAppId(SavedList list, ModListEntry entry)
    {
        if (entry.Source != ModListEntrySource.Local)
        {
            return null;
        }
        if (entry.Resolve() is { } package && package.SteamDlcAppId.TryUnwrap(out Steamworks.AppId appId))
        {
            return appId.Value;
        }
        return list.Extras.Get<RequiredDlcsExtra>() is { } dlcs && dlcs.AppIdsByName.TryGetValue(entry.Name, out uint savedAppId) ? savedAppId : null;
    }

    // VARINTS //

    // 7 bits per byte
    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static ulong ReadVarint(byte[] bytes, int length, ref int position, ulong maxValue = ulong.MaxValue)
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (position >= length)
            {
                throw new FormatException("it ends too early");
            }
            byte current = bytes[position++];
            value |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                return value <= maxValue ? value : throw new FormatException("a number is out of range");
            }
        }
        throw new FormatException("a number is too long");
    }

    private static ulong ZigZagEncode(long value) => (ulong)((value << 1) ^ (value >> 63));

    private static long ZigZagDecode(ulong value) => (long)(value >> 1) ^ -(long)(value & 1);

    // CHECKSUM //

    // CRC-16/CCITT-FALSE
    private static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte current in data)
        {
            crc ^= (ushort)(current << 8);
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }
        return crc;
    }

    // TEXT //

    private static void WriteString(Stream stream, string text, int maxBytes)
    {
        byte[] textBytes = TruncateUtf8(text, maxBytes);
        WriteVarint(stream, (ulong)textBytes.Length);
        stream.Write(textBytes);
    }

    private static string ReadString(byte[] bytes, int length, ref int position, int maxBytes)
    {
        int textLength = (int)ReadVarint(bytes, length, ref position, maxValue: (ulong)maxBytes);
        if (position + textLength > length)
        {
            throw new FormatException("a name is cut off");
        }
        string text = Encoding.UTF8.GetString(bytes, position, textLength);
        position += textLength;
        return text;
    }

    private static string ToBase64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[]? FromBase64Url(string text)
    {
        string base64 = text.Replace('-', '+').Replace('_', '/');
        base64 += (base64.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => ""
        };
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Cuts the given text down to a number of UTF-8 bytes without splitting a character</summary>
    private static byte[] TruncateUtf8(string text, int maxBytes)
    {
        while (Encoding.UTF8.GetByteCount(text) > maxBytes)
        {
            text = text[..^1];
            // Don't leave half of a surrogate pair behind
            if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
            {
                text = text[..^1];
            }
        }
        return Encoding.UTF8.GetBytes(text);
    }
}
