using System.IO.Compression;
using sharpcommander.FileSystems;
using sharpcommander.Operations;
using Xunit;

namespace sharpcommander.tests;

public sealed class ArchiveExtractionTests
{
    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("/outside.txt")]
    [InlineData("C:/outside.txt")]
    [InlineData("//server/share/outside.txt")]
    public void Zip_paths_never_write_outside_the_selected_destination(string entryName)
    {
        using var tree = new TempTree();
        string outside = Path.Combine(tree.Root, "outside.txt");
        File.WriteAllText(outside, "sentinel");
        string archive = tree.CreateZip((zip) => AddEntry(zip, entryName, "attacker"));
        string destination = tree.Directory("selected");

        try
        {
            Extract(archive, destination);
        }
        catch (InvalidDataException)
        {
            // Refusal is safe too; absolute forms may instead be normalized below the target.
        }

        Assert.Equal("sentinel", File.ReadAllText(outside));
        Assert.All(Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories), path =>
            Assert.StartsWith(Path.GetFullPath(destination) + Path.DirectorySeparatorChar, Path.GetFullPath(path),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
    }

    [Fact]
    public void Zip_entry_cannot_follow_a_preexisting_directory_symlink_outside_the_destination()
    {
        using var tree = new TempTree();
        string destination = tree.Directory("selected");
        string outside = tree.Directory("outside");
        string escaped = Path.Combine(outside, "escaped.txt");
        Directory.CreateSymbolicLink(Path.Combine(destination, "link"), outside);
        string archive = tree.CreateZip(zip => AddEntry(zip, "link/escaped.txt", "attacker"));

        Extract(archive, destination);

        Assert.False(File.Exists(escaped));
        Assert.Empty(Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Duplicate_zip_entries_obey_the_overwrite_answer()
    {
        using var tree = new TempTree();
        string archive = tree.CreateZip(zip =>
        {
            AddEntry(zip, "same.txt", "first");
            AddEntry(zip, "same.txt", "second");
        });
        string destination = tree.Directory("selected");
        int prompts = 0;

        Extract(archive, destination, _ =>
        {
            prompts++;
            return OverwriteAnswer.No;
        });

        Assert.Equal(1, prompts);
        Assert.Equal("first", File.ReadAllText(Path.Combine(destination, "same.txt")));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("gz")]
    public void Oversized_expansion_is_refused_before_output_exceeds_the_limit(string kind)
    {
        using var tree = new TempTree();
        const int maximumExpandedBytes = 8 * 1024 * 1024;
        const int expandedBytes = maximumExpandedBytes + 1;
        string destination = tree.Directory("selected");
        string archive = kind == "zip"
            ? tree.CreateZip(zip => AddEntry(zip, "large.bin", new string('x', expandedBytes)))
            : tree.CreateGZip("large.bin.gz", expandedBytes);

        Exception? failure = Record.Exception(() => Extract(archive, destination));

        Assert.IsType<InvalidDataException>(failure);
        Assert.All(Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories), path =>
            Assert.InRange(new FileInfo(path).Length, 0, maximumExpandedBytes));
    }

    [Fact]
    public void Excessively_deep_zip_paths_are_refused_without_creating_output()
    {
        using var tree = new TempTree();
        const int maximumDepth = 64;
        string destination = tree.Directory("selected");
        string nested = string.Join('/', Enumerable.Repeat("d", maximumDepth + 1)) + "/file.txt";
        string archive = tree.CreateZip(zip => AddEntry(zip, nested, "inside"));

        Exception? failure = Record.Exception(() => Extract(archive, destination));

        Assert.IsType<InvalidDataException>(failure);
        Assert.Empty(Directory.EnumerateFileSystemEntries(destination, "*", SearchOption.AllDirectories));
    }

    private static void Extract(string archive, string destination, Func<string, OverwriteAnswer>? askOverwrite = null)
    {
        var info = new FileInfo(archive);
        FileEntry item = new(info.Name, info.FullName, false, info.Length, info.LastWriteTime);
        var context = new OperationContext(CancellationToken.None, _ => { }, askOverwrite ?? (_ => OverwriteAnswer.No));
        FileOperations.Extract(context, LocalFileSystem.Instance, [item], LocalFileSystem.Instance, destination);
    }

    private static void AddEntry(ZipArchive archive, string name, string value)
    {
        using StreamWriter writer = new(archive.CreateEntry(name).Open());
        writer.Write(value);
    }

    private sealed class TempTree : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "SharpCommander-archive-tests", Guid.NewGuid().ToString("N"));

        public TempTree() => System.IO.Directory.CreateDirectory(Root);

        public string Directory(string name)
        {
            string path = Path.Combine(Root, name);
            System.IO.Directory.CreateDirectory(path);
            return path;
        }

        public string CreateZip(Action<ZipArchive> addEntries)
        {
            string path = Path.Combine(Root, "test.zip");
            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                addEntries(zip);
            }
            return path;
        }

        public string CreateGZip(string name, int size)
        {
            string path = Path.Combine(Root, name);
            using FileStream file = File.Create(path);
            using var gzip = new GZipStream(file, CompressionLevel.Optimal);
            using var content = new StreamWriter(gzip);
            content.Write(new string('x', size));
            return path;
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A failed assertion can leave an open stream on some platforms.
            }
            catch (UnauthorizedAccessException)
            {
                // Cleanup should not hide the actual test failure.
            }
        }
    }
}
