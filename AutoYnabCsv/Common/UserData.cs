namespace AutoYnabCsv.Common;

/// <summary>Where this app keeps its data — the mail index, the request ledger — per operating system.</summary>
public static class UserData
{
    public static string Directory()
    {
        var root =
            OperatingSystem.IsMacOS() ? Path.Combine(Home(), "Library", "Application Support")
            : OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Path.Combine(
                Environment.GetEnvironmentVariable("XDG_DATA_HOME")
                    ?? Path.Combine(Home(), ".local", "share")
            );

        var directory = Path.Combine(root, "auto-ynab-csv");
        System.IO.Directory.CreateDirectory(directory);
        return directory;
    }

    private static string Home() =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
