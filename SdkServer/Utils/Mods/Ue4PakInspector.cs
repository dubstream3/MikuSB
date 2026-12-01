using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;

namespace MikuSB.SdkServer.Utils.Mods;

/// <summary>
/// L2 unencrypted Unreal Engine 4 <c>.pak</c> inspector. Reads only the footer and index block (a few
/// kilobytes even for a 250 MB archive), rejects encrypted index flags, and extracts normalized internal
/// asset paths (<c>Game/Content/...</c>) for both content-based mod recognition and cross-mod conflict
/// detection.
/// </summary>
public static class Ue4PakInspector
{
    private const uint PakMagic = 0x5A6F12E1u;
    private const int TailScanBytes = 512;
    private const int MaxIndexBytes = 64 * 1024 * 1024;
    private const int MaxEntries = 500_000;
    private const int SampleLimit = 16;

    private sealed record CacheKey(string Path, long Length, long ModifiedTicks);

    private static readonly ConcurrentDictionary<CacheKey, PakInspectionResult> Cache = new();

    public static PakInspectionResult Inspect(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
                return Fail("file not found");

            var key = new CacheKey(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            if (Cache.TryGetValue(key, out var cached))
                return cached;

            var result = InspectUncached(info.FullName, info.Length);
            if (Cache.Count > 512)
                Cache.Clear();
            Cache[key] = result;
            return result;
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    private static PakInspectionResult InspectUncached(string filePath, long fileSize)
    {
        if (fileSize < 44)
            return Fail("file too small to be a UE4 pak archive");

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var tailLen = (int)Math.Min(fileSize, TailScanBytes);
        var tailStart = fileSize - tailLen;
        var tail = new byte[tailLen];
        stream.Seek(tailStart, SeekOrigin.Begin);
        ReadExact(stream, tail);

        var footer = FindFooter(tail, fileSize);
        if (footer is null)
            return Fail("UE4 pak magic (0x5A6F12E1) not found in footer");

        if (footer.EncryptedIndex)
        {
            return new PakInspectionResult(
                Valid: false,
                IsEncrypted: true,
                Version: footer.Version,
                MountPoint: "",
                EntryCount: 0,
                SamplePaths: [],
                AllPaths: [],
                Error: "encrypted pak index is not supported (mod paks must be unencrypted)");
        }

        if (footer.IndexOffset < 0 || footer.IndexSize <= 0 || footer.IndexSize > MaxIndexBytes ||
            footer.IndexOffset + footer.IndexSize > fileSize)
        {
            return Fail($"invalid pak index range (offset={footer.IndexOffset}, size={footer.IndexSize})");
        }

        var indexBytes = new byte[footer.IndexSize];
        stream.Seek(footer.IndexOffset, SeekOrigin.Begin);
        ReadExact(stream, indexBytes);

        return footer.Version >= 10
            ? ParseV10PlusIndex(stream, fileSize, footer.Version, indexBytes)
            : ParseLegacyIndex(footer.Version, indexBytes);
    }

    private sealed record FooterInfo(uint Version, long IndexOffset, long IndexSize, bool EncryptedIndex);

    private static FooterInfo? FindFooter(byte[] tail, long fileSize)
    {
        // Prefer standard footer distances from EOF (v11 / v8B = 204, v8A = 172, v7 = 68, v4-6 = 44),
        // then fall back to scanning backwards across the tail buffer.
        int[] preferredDistances = [204, 172, 68, 44];
        foreach (var dist in preferredDistances)
        {
            var pos = tail.Length - dist;
            if (pos >= 0 && TryReadFooterAt(tail, pos, fileSize, out var info))
                return info;
        }

        for (var pos = tail.Length - 24; pos >= 0; pos--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(pos, 4)) != PakMagic)
                continue;
            if (TryReadFooterAt(tail, pos, fileSize, out var info))
                return info;
        }

        return null;
    }

    private static bool TryReadFooterAt(byte[] tail, int magicPos, long fileSize, out FooterInfo? info)
    {
        info = null;
        if (magicPos < 0 || magicPos + 24 > tail.Length)
            return false;

        if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(magicPos, 4)) != PakMagic)
            return false;

        var version = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(magicPos + 4, 4));
        if (version is < 1 or > 12)
            return false;

        var indexOffset = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(magicPos + 8, 8));
        var indexSize = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(magicPos + 16, 8));
        if (indexOffset < 0 || indexSize <= 0 || indexOffset + indexSize > fileSize)
            return false;

        // From pak v4 onward, bEncryptedIndex is the single byte right before the 4-byte magic.
        var encrypted = version >= 4 && magicPos >= 1 && tail[magicPos - 1] != 0;
        info = new FooterInfo(version, indexOffset, indexSize, encrypted);
        return true;
    }

    /// <summary>
    /// Parses UE 4.25–4.27 / UE5 v10–v11 primary index + FullDirectoryIndex.
    /// Layout verified against Snowbreak 3.6 mod paks (v11, footer offset 204, Fnv64BugFix).
    /// </summary>
    private static PakInspectionResult ParseV10PlusIndex(Stream stream, long fileSize, uint version, byte[] primary)
    {
        var offset = 0;
        if (!TryReadFString(primary, ref offset, out var mountPoint))
            return Fail("failed to read pak mount point");

        if (offset + 16 > primary.Length)
            return Fail("truncated v10+ primary index header");

        var numEntries = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset, 4));
        offset += 4;
        if (numEntries < 0 || numEntries > MaxEntries)
            return Fail($"implausible entry count: {numEntries}");

        // PathHashSeed (uint64)
        offset += 8;

        var hasPathHashIndex = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset, 4));
        offset += 4;
        if (hasPathHashIndex != 0)
        {
            // PathHashIndexOffset (8) + PathHashIndexSize (8) + PathHashIndexHash (20)
            if (offset + 36 > primary.Length)
                return Fail("truncated PathHashIndex metadata");
            offset += 36;
        }

        if (offset + 4 > primary.Length)
            return Fail("truncated FullDirectoryIndex flag");

        var hasFullDirIndex = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset, 4));
        offset += 4;

        var paths = new List<string>(Math.Min(numEntries, 4096));
        if (hasFullDirIndex != 0)
        {
            if (offset + 16 > primary.Length)
                return Fail("truncated FullDirectoryIndex offset/size");

            var fdiOffset = BinaryPrimitives.ReadInt64LittleEndian(primary.AsSpan(offset, 8));
            var fdiSize = BinaryPrimitives.ReadInt64LittleEndian(primary.AsSpan(offset + 8, 8));
            if (fdiOffset < 0 || fdiSize <= 0 || fdiSize > MaxIndexBytes || fdiOffset + fdiSize > fileSize)
                return Fail($"invalid FullDirectoryIndex range ({fdiOffset}, {fdiSize})");

            var fdi = new byte[fdiSize];
            stream.Seek(fdiOffset, SeekOrigin.Begin);
            ReadExact(stream, fdi);

            var fdiPos = 0;
            if (fdiPos + 4 > fdi.Length)
                return Fail("empty FullDirectoryIndex");

            var dirCount = BinaryPrimitives.ReadInt32LittleEndian(fdi.AsSpan(fdiPos, 4));
            fdiPos += 4;
            if (dirCount < 0 || dirCount > MaxEntries)
                return Fail($"implausible directory count: {dirCount}");

            for (var d = 0; d < dirCount; d++)
            {
                if (!TryReadFString(fdi, ref fdiPos, out var dirName))
                    return Fail("corrupt directory name in FullDirectoryIndex");
                if (fdiPos + 4 > fdi.Length)
                    return Fail("truncated file count in FullDirectoryIndex");

                var fileCount = BinaryPrimitives.ReadInt32LittleEndian(fdi.AsSpan(fdiPos, 4));
                fdiPos += 4;
                if (fileCount < 0 || fileCount > MaxEntries)
                    return Fail($"implausible file count in directory '{dirName}': {fileCount}");

                for (var f = 0; f < fileCount; f++)
                {
                    if (!TryReadFString(fdi, ref fdiPos, out var fileName))
                        return Fail("corrupt file name in FullDirectoryIndex");
                    if (fdiPos + 4 > fdi.Length)
                        return Fail("truncated entry offset in FullDirectoryIndex");
                    fdiPos += 4; // EncodedEntryOffset (int32)

                    var normalized = NormalizePakPath(mountPoint, dirName, fileName);
                    if (normalized.Length > 0)
                        paths.Add(normalized);
                }
            }
        }

        return new PakInspectionResult(
            Valid: true,
            IsEncrypted: false,
            Version: version,
            MountPoint: mountPoint,
            EntryCount: numEntries > 0 ? numEntries : paths.Count,
            SamplePaths: paths.Take(SampleLimit).ToArray(),
            AllPaths: paths,
            Error: "");
    }

    /// <summary>
    /// Fallback parser for older unencrypted UE4 paks (v3–v9), where the index lists entries linearly.
    /// </summary>
    private static PakInspectionResult ParseLegacyIndex(uint version, byte[] index)
    {
        var offset = 0;
        if (!TryReadFString(index, ref offset, out var mountPoint))
            return Fail("failed to read legacy pak mount point");

        if (offset + 4 > index.Length)
            return Fail("truncated legacy pak entry count");

        var numEntries = BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(offset, 4));
        offset += 4;
        if (numEntries < 0 || numEntries > MaxEntries)
            return Fail($"implausible legacy entry count: {numEntries}");

        var paths = new List<string>(Math.Min(numEntries, 4096));
        for (var i = 0; i < numEntries; i++)
        {
            if (!TryReadFString(index, ref offset, out var relPath))
                break;

            var normalized = NormalizePakPath(mountPoint, "", relPath);
            if (normalized.Length > 0)
                paths.Add(normalized);

            // Skip FPakEntry payload in index:
            // Pos(8) + Size(8) + UncompressedSize(8) + CompressionMethod(4) + [Timestamp(8) if v==1] + Hash(20)
            var headerSize = version == 1 ? 56 : 48;
            if (offset + headerSize > index.Length)
                break;

            var compressionMethod = BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(offset + 24, 4));
            offset += headerSize;

            if (version >= 3)
            {
                if (compressionMethod != 0)
                {
                    if (offset + 4 > index.Length) break;
                    var blockCount = BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(offset, 4));
                    offset += 4;
                    if (blockCount < 0 || offset + (long)blockCount * 16 > index.Length) break;
                    offset += blockCount * 16;
                }

                // Flags(1) + CompressionBlockSize(4)
                if (offset + 5 > index.Length) break;
                var flags = index[offset];
                if ((flags & 0x01) != 0)
                {
                    return new PakInspectionResult(
                        Valid: false,
                        IsEncrypted: true,
                        Version: version,
                        MountPoint: mountPoint,
                        EntryCount: numEntries,
                        SamplePaths: [],
                        AllPaths: [],
                        Error: "encrypted pak entry is not supported");
                }

                offset += 5;
            }
        }

        return new PakInspectionResult(
            Valid: true,
            IsEncrypted: false,
            Version: version,
            MountPoint: mountPoint,
            EntryCount: numEntries,
            SamplePaths: paths.Take(SampleLimit).ToArray(),
            AllPaths: paths,
            Error: "");
    }

    private static bool TryReadFString(byte[] buffer, ref int offset, out string value)
    {
        value = "";
        if (offset + 4 > buffer.Length)
            return false;

        var len = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4));
        offset += 4;

        if (len == 0)
            return true;

        if (len > 0)
        {
            if (len > 4096 || offset + len > buffer.Length)
                return false;
            var byteLen = buffer[offset + len - 1] == 0 ? len - 1 : len;
            value = Encoding.UTF8.GetString(buffer, offset, byteLen);
            offset += len;
            return true;
        }

        var charCount = -len;
        var utf16Bytes = charCount * 2;
        if (charCount > 4096 || offset + utf16Bytes > buffer.Length)
            return false;
        var decoded = Encoding.Unicode.GetString(buffer, offset, utf16Bytes);
        value = decoded.TrimEnd('\0');
        offset += utf16Bytes;
        return true;
    }

    private static string NormalizePakPath(string mountPoint, string dirName, string fileName)
    {
        var mount = (mountPoint ?? "").Replace('\\', '/');
        while (mount.StartsWith("../", StringComparison.Ordinal))
            mount = mount[3..];
        mount = mount.Trim('/');

        var dir = (dirName ?? "").Replace('\\', '/').Trim('/');
        var file = (fileName ?? "").Replace('\\', '/').TrimStart('/');

        var parts = new List<string>(3);
        if (mount.Length > 0) parts.Add(mount);
        if (dir.Length > 0) parts.Add(dir);
        if (file.Length > 0) parts.Add(file);
        return string.Join('/', parts);
    }

    private static void ReadExact(Stream stream, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n <= 0)
                throw new EndOfStreamException("Unexpected end of pak file.");
            read += n;
        }
    }

    private static PakInspectionResult Fail(string error) =>
        new(false, false, 0, "", 0, [], [], error);
}
