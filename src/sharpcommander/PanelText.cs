using System.Globalization;

namespace sharpcommander;

/// <summary>One step of a path shown as breadcrumbs: its label and the path that clicking it goes to.</summary>
internal sealed record Crumb(string Label, string Path);

/// <summary>
/// The texts and splits behind the panel header and the panel status line. Plain code, no Windows Forms,
/// so it is covered by the unit tests (SCM-10).
/// </summary>
internal static class PanelText
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>A size as people read it: "512 B", "4 KB", "1,3 MB" (one decimal at most, in the culture's separator).</summary>
    public static string FormatSize(long bytes, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (bytes < 0)
        {
            bytes = 0;
        }

        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        // Bytes are whole; above that one decimal, and none once the number has two digits ("12 KB", "1,3 MB").
        string number = unit == 0 || Math.Round(value, 1) >= 10
            ? Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("0", culture)
            : Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.#", culture);
        return $"{number} {Units[unit]}";
    }

    /// <summary>Splits a path into breadcrumbs: the root first ("C:\", "\\server\share\", "/"), then one crumb per folder.</summary>
    public static IReadOnlyList<Crumb> SplitPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return [];
        }

        string root;
        char separator;
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // \\server\share\folder: the server and the share together are the root.
            string[] parts = path[2..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return [new Crumb(path, path)];
            }
            root = $@"\\{parts[0]}\{parts[1]}\";
            return Build(root, '\\', parts[2..]);
        }
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        {
            root = $@"{path[0]}:\";
            separator = '\\';
            return Build(root, separator, path[2..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries));
        }
        if (path[0] == '/')
        {
            return Build("/", '/', path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }
        return [new Crumb(path, path)];
    }

    private static List<Crumb> Build(string root, char separator, string[] folders)
    {
        var crumbs = new List<Crumb> { new(root, root) };
        string current = root;
        foreach (string folder in folders)
        {
            current = current.EndsWith(separator) ? current + folder : current + separator + folder;
            crumbs.Add(new Crumb(folder, current));
        }
        return crumbs;
    }

    /// <summary>
    /// A history of visited folders for the back and forward buttons. Going somewhere new drops what was forward.
    /// </summary>
    internal sealed class History
    {
        private readonly List<string> entries = [];
        private int index = -1;

        public string? Current => index >= 0 ? entries[index] : null;

        public bool CanGoBack => index > 0;

        public bool CanGoForward => index >= 0 && index < entries.Count - 1;

        /// <summary>Records a visited folder; the folder already shown is not added twice.</summary>
        public void Visit(string path, StringComparison comparison)
        {
            if (Current is { } current && string.Equals(current, path, comparison))
            {
                return;
            }
            entries.RemoveRange(index + 1, entries.Count - index - 1);
            entries.Add(path);
            index++;
        }

        public string? Back() => CanGoBack ? entries[--index] : null;

        public string? Forward() => CanGoForward ? entries[++index] : null;
    }
}
