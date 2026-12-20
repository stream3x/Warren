using System.Text;

namespace Warren;

/// <summary>
/// Runs a cleanup command in a terminal window.
///
/// The command goes into a small script. The person sees the command and its output, types their
/// password if sudo asks, and answers any other question. The script deletes itself when it starts.
/// </summary>
public static class TerminalCommand
{
    /// <summary>The script deletes <paramref name="marker"/> when the command ends, also after Ctrl+C or when the window is closed.</summary>
    public static string Script(string command, string? marker = null) => string.Join("\n",
        "#!/bin/bash",
        "# Written by Warren to run one cleanup command. It deletes itself when it starts.",
        "rm -f -- \"$0\"",
        $"printf '\\033[1m%s\\033[0m\\n\\n' {Quoted("$ " + command)}",
        marker is null ? "" : $"finished() {{ rm -f -- {Quoted(marker)}; }}; trap finished EXIT",
        command,
        "code=$?",
        marker is null ? "" : "finished",
        "echo",
        "if [ $code -eq 0 ]; then",
        $"  echo {Quoted(L.T("Done. Warren is updating to show the space you got back."))}",
        "else",
        $"  echo {StatusLine}",
        "fi",
        $"echo {Quoted(L.T("You can close this window."))}",
        // Stay open so the output can be read.
        "exec \"${SHELL:-/bin/bash}\"", "");

    /// <summary>"The command ended with status N." with N filled in by the shell.</summary>
    static string StatusLine
    {
        get
        {
            const string marker = "\u0001";
            return string.Join("\"$code\"", L.T("The command ended with status %@.", marker).Split(marker).Select(Quoted));
        }
    }

    /// <summary>Single-quotes text for the shell, so nothing in a path or a translation can run.</summary>
    public static string Quoted(string text) => "'" + text.Replace("'", "'\\''") + "'";

    /// <summary>
    /// Makes items that belong to another account (often root, left by a container) the person's own, so
    /// they can be moved. Never follows symbolic links.
    /// </summary>
    public static string TakeOwnership(IEnumerable<string> paths) =>
        $"sudo chown -Rh {Libc.geteuid()}:{Libc.getegid()} -- {string.Join(' ', paths.Select(Quoted))}";

    /// <summary>Owning an item is enough to move it only when its folder is already the person's to change.</summary>
    public static bool OwnershipWouldHelp(string path) =>
        OperatingSystem.IsLinux() && Path.GetDirectoryName(path) is { } folder && Libc.CanWrite(folder);

    /// <summary>Writes the script to a temporary file only this account can read, and returns its path.</summary>
    public static string WriteScript(string command, string? marker = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"warren-{Guid.NewGuid():N}.sh");
        using var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        file.Write(Encoding.UTF8.GetBytes(Script(command, marker)));
        return path;
    }

    /// <summary>Terminal apps and how each is told to run a program, the system's own choice first.</summary>
    public static readonly (string Program, string[] Arguments)[] Terminals =
    [
        ("xdg-terminal-exec", []), ("x-terminal-emulator", ["-e"]), ("ptyxis", ["--"]), ("kgx", ["--"]),
        ("gnome-terminal", ["--"]), ("konsole", ["-e"]), ("xfce4-terminal", ["-x"]), ("mate-terminal", ["-x"]),
        ("terminator", ["-x"]), ("kitty", []), ("alacritty", ["-e"]),
        ("foot", []), ("wezterm", ["start", "--"]), ("ghostty", ["-e"]), ("xterm", ["-e"]),
    ];

    /// <summary>Where a program is, or null when it isn't installed.</summary>
    public static string? FindProgram(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':')
        .Where(d => d.StartsWith('/')).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
}
