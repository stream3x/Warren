namespace Warren;

/// <summary>
/// Tells Warren when a command it opened in a terminal window has ended. The window outlives the
/// command, so waiting for the window isn't enough: the script deletes a marker file instead.
/// </summary>
public static class CommandMarker
{
    public static string Create()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"warren-{Guid.NewGuid():N}.running");
        using (new FileStream(path, FileMode.CreateNew)) { }
        return path;
    }

    /// <summary>Returns once the marker is gone, or <paramref name="windowClosed"/> says the script can't delete it any more.</summary>
    public static async Task WaitAsync(string path, Func<bool>? windowClosed = null)
    {
        while (File.Exists(path))
        {
            if (windowClosed?.Invoke() == true) { Delete(path); return; }
            await Task.Delay(500);
        }
    }

    public static void Delete(string path)
    {
        try { File.Delete(path); } catch (Exception) { }
    }
}
