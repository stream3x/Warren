namespace Warren;

/// <summary>
/// Runs a cleanup command in a new PowerShell window.
///
/// The command goes into a small .ps1 script that PowerShell runs. The person sees the command
/// and its output, and answers any prompt it asks (docker system prune asks y/N). The script
/// deletes itself when it starts.
/// </summary>
public static class TerminalCommand
{
    /// <summary>
    /// The script PowerShell runs: show the command, run it, report how it ended. It deletes
    /// <paramref name="marker"/> when the command ends, also after Ctrl+C.
    /// </summary>
    public static string Script(string command, string? marker = null) => string.Join("\r\n",
        "# Written by Warren to run one cleanup command. It deletes itself when it starts.",
        "Remove-Item -LiteralPath $PSCommandPath -ErrorAction SilentlyContinue",
        "Clear-Host",
        $"Write-Host {Quoted("> " + command)} -ForegroundColor Cyan",
        "Write-Host ''",
        "$global:LASTEXITCODE = 0",
        "$ok = $true",
        "try {",
        $"  {command}",
        "  if (-not $?) { $ok = $false }",
        "} catch { Write-Host $_ -ForegroundColor Red; $ok = $false }",
        marker is null ? "" : $"finally {{ Remove-Item -LiteralPath {Quoted(marker)} -ErrorAction SilentlyContinue }}",
        "$code = $LASTEXITCODE",
        "if ($code -ne 0) { $ok = $false }",
        "Write-Host ''",
        "if ($ok) {",
        $"  Write-Host {Quoted(L.T("Done. Warren is updating to show the space you got back."))}",
        "} else {",
        $"  Write-Host ({StatusLine})",
        "}",
        $"Write-Host {Quoted(L.T("You can close this window."))}");

    /// <summary>"The command ended with status N." with N filled in by PowerShell from $code.</summary>
    static string StatusLine
    {
        get
        {
            const string marker = "\u0001";
            var text = L.T("The command ended with status %@.", marker);
            return string.Join(" + [string]$code + ", text.Split(marker).Select(Quoted));
        }
    }

    /// <summary>Single-quotes text for PowerShell, so a translation can't run anything.</summary>
    public static string Quoted(string text) => "'" + text.Replace("'", "''") + "'";

    /// <summary>Writes the script to a temporary file and returns its path.</summary>
    public static string WriteScript(string command, string? marker = null)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Warren-{Guid.NewGuid():N}.ps1");
        // With a byte order mark, so Windows PowerShell 5 reads translated text as UTF-8.
        File.WriteAllText(path, Script(command, marker), new System.Text.UTF8Encoding(true));
        return path;
    }
}
