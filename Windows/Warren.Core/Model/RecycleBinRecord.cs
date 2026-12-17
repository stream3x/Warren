using System.Text;

namespace Warren;

/// <summary>
/// How Windows keeps a recycled item, so Warren can put one in the Recycle Bin itself: a rename
/// into <c>X:\$Recycle.Bin\&lt;SID&gt;</c> is instant, where asking the shell to recycle a folder
/// first reads every file inside it. The Recycle Bin holds each item as a pair:
/// <c>$R&lt;stem&gt;&lt;ext&gt;</c>, the item itself, renamed, and <c>$I&lt;stem&gt;&lt;ext&gt;</c>, a small record
/// of where it came from, its size and when it was deleted. File Explorer lists the records and
/// restores an item by renaming <c>$R…</c> back to the path in its record.
/// </summary>
public static class RecycleBinRecord
{
    /// <summary>The record format Windows 10 and 11 write: the path's length is stored, so any length works.</summary>
    public const long Version = 2;

    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    /// <summary>Six random letters and digits, as Windows names them.</summary>
    public static string Stem(Random random)
    {
        var chars = new char[6];
        for (int i = 0; i < chars.Length; i++) chars[i] = Alphabet[random.Next(Alphabet.Length)];
        return new string(chars);
    }

    /// <summary>
    /// The item's extension, which Windows keeps on both names (folders too) so the Recycle Bin
    /// shows the right icon. Restoring uses the path in the record, not this.
    /// </summary>
    public static string Extension(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var name = trimmed[(trimmed.LastIndexOf('\\') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[dot..] : "";
    }

    /// <summary>
    /// The Recycle Bin folder for <paramref name="path"/>: the one on the same drive, so moving there
    /// is a rename. Null for a drive's root, a network path, or anything already in a Recycle Bin.
    /// </summary>
    public static string? BinFolder(string path, string sid)
    {
        // A drive letter path such as C:\Users\me. Read by hand: Path.GetPathRoot only knows drive letters on Windows.
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return null;
        var root = path[..3];
        var rest = path[3..].TrimEnd('\\');
        if (rest.Length == 0) return null;
        if (rest.StartsWith("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) return null;
        return root + @"$Recycle.Bin\" + sid;
    }

    /// <summary>The bytes of a <c>$I</c> record: version, size, deletion time, then the original path.</summary>
    public static byte[] Info(string originalPath, long size, DateTime deletedUtc)
    {
        var path = originalPath + "\0";
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true))
        {
            writer.Write(Version);
            writer.Write(Math.Max(0, size));
            writer.Write(deletedUtc.ToFileTimeUtc());
            writer.Write(path.Length);
            writer.Write(Encoding.Unicode.GetBytes(path));
        }
        return stream.ToArray();
    }

    /// <summary>Reads a version 2 record back. Null when the bytes aren't one.</summary>
    public static (string Path, long Size, DateTime DeletedUtc)? Read(byte[] data)
    {
        if (data.Length < 28) return null;
        using var reader = new BinaryReader(new MemoryStream(data), Encoding.Unicode);
        if (reader.ReadInt64() != Version) return null;
        long size = reader.ReadInt64();
        long time = reader.ReadInt64();
        int length = reader.ReadInt32();
        if (length < 1 || data.Length != 28 + length * 2) return null;
        var path = Encoding.Unicode.GetString(reader.ReadBytes(length * 2)).TrimEnd('\0');
        return (path, size, DateTime.FromFileTimeUtc(time));
    }
}
