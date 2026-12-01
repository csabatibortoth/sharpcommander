namespace sharpcommander.Localization;

// Keep the cross-platform tests independent of the Windows Forms resource manager.
internal static class Strings
{
    public static string StatusScanning => "Scanning";
    public static string UnsafeArchiveEntry(string name) => $"Unsafe archive entry: {name}";
    public static string UnsupportedArchive(string name) => $"Unsupported archive: {name}";
    public static string SameSourceAndTarget(string name) => $"Same source and target: {name}";
}
