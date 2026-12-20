using System.Diagnostics;
using System.Text;

namespace Warren;

/// <summary>
/// Reads folders that only an administrator can, through a copy of Warren that pkexec starts after the
/// system has asked for a password.
///
/// The window itself never runs as root. The helper can do one thing: given a folder's path, say what's
/// in it and how big it is. It can't open, change, move or delete anything, and it quits with Warren.
/// </summary>
public sealed class AdminLister : IDirectoryLister, IDisposable
{
    public const string Argument = "--list-folders";
    static readonly byte[] Greeting = "WARREN1\n"u8.ToArray();

    readonly Process? process;
    readonly BinaryReader reader;
    readonly BinaryWriter writer;
    readonly object gate = new();
    bool broken;

    public bool IsRunning => !broken && process is not { HasExited: true };

    internal AdminLister(Process? process, Stream fromHelper, Stream toHelper)
    {
        this.process = process;
        reader = new BinaryReader(fromHelper, Encoding.UTF8);
        writer = new BinaryWriter(toHelper, Encoding.UTF8);
    }

    /// <summary>Asks for permission and starts the helper. Null when the person said no or pkexec can't ask.</summary>
    public static async Task<AdminLister?> StartAsync()
    {
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo("pkexec")
            {
                ArgumentList = { "--disable-internal-agent", Environment.ProcessPath!, Argument },
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false,
            });
            if (process is null) return null;
            var answer = new byte[Greeting.Length];
            await process.StandardOutput.BaseStream.ReadExactlyAsync(answer);
            if (answer.AsSpan().SequenceEqual(Greeting))
                return new AdminLister(process, process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        }
        catch (Exception) { /* no pkexec, or it ended without starting the helper */ }
        process?.Dispose();
        return null;
    }

    public List<DirEntry>? List(string path)
    {
        // The scanner's threads share one helper, so one question at a time.
        lock (gate)
        {
            if (broken) return null;
            try
            {
                writer.Write(path);
                writer.Flush();
                int count = reader.ReadInt32();
                if (count < 0) return null;
                var result = new List<DirEntry>(Math.Min(count, 4096));
                for (int i = 0; i < count; i++)
                {
                    var name = reader.ReadString();
                    var flags = reader.ReadByte();
                    var size = reader.ReadInt64();
                    var ticks = reader.ReadInt64();
                    result.Add(new DirEntry(name, (flags & 1) != 0, size,
                        ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc), reader.ReadInt64(), (flags & 2) != 0));
                }
                return result;
            }
            catch (Exception) { broken = true; return null; }
        }
    }

    /// <summary>The helper's whole job: answer until Warren closes the pipe.</summary>
    public static int Serve(Stream input, Stream output, IDirectoryLister lister)
    {
        output.Write(Greeting);
        output.Flush();
        using var reader = new BinaryReader(input, Encoding.UTF8);
        using var writer = new BinaryWriter(new BufferedStream(output, 1 << 16), Encoding.UTF8);
        while (true)
        {
            string path;
            try { path = reader.ReadString(); } catch (IOException) { return 0; }
            var entries = path.StartsWith('/') ? lister.List(path) : null;
            try
            {
                writer.Write(entries?.Count ?? -1);
                foreach (var e in entries ?? [])
                {
                    writer.Write(e.Name);
                    writer.Write((byte)((e.IsDirectory ? 1 : 0) | (e.IsLink ? 2 : 0)));
                    writer.Write(e.AllocatedSize);
                    writer.Write(e.LastAccess?.Ticks ?? 0);
                    writer.Write(e.FileId);
                }
                writer.Flush();
            }
            catch (IOException) { return 0; } // Warren is gone
        }
    }

    public void Dispose()
    {
        broken = true;
        try { writer.Dispose(); } catch (Exception) { }
        process?.Dispose();
    }
}
