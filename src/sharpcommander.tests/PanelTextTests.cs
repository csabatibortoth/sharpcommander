using Xunit;
using System.Globalization;

namespace sharpcommander.tests;

public class PanelTextTests
{
    private static readonly CultureInfo Hungarian = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(12 * 1024, "12 KB")]
    [InlineData(1024 * 1024 + 300 * 1024, "1.3 MB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5 GB")]
    [InlineData(-5, "0 B")]
    public void Sizes_are_written_the_way_people_read_them(long bytes, string expected) =>
        Assert.Equal(expected, PanelText.FormatSize(bytes, English));

    [Fact]
    public void The_decimal_separator_follows_the_culture() =>
        Assert.Equal("1,3 MB", PanelText.FormatSize(1024 * 1024 + 300 * 1024, Hungarian));

    [Fact]
    public void A_size_just_below_ten_does_not_round_up_to_ten_decimals() =>
        Assert.Equal("10 KB", PanelText.FormatSize((long)(9.97 * 1024), English));

    [Fact]
    public void A_drive_path_is_split_into_the_drive_and_its_folders()
    {
        var crumbs = PanelText.SplitPath(@"C:\Users\anna");
        Assert.Equal([@"C:\", "Users", "anna"], crumbs.Select(c => c.Label));
        Assert.Equal([@"C:\", @"C:\Users", @"C:\Users\anna"], crumbs.Select(c => c.Path));
    }

    [Fact]
    public void A_drive_root_is_one_crumb() =>
        Assert.Equal([@"D:\"], PanelText.SplitPath(@"D:\").Select(c => c.Path));

    [Fact]
    public void A_network_share_is_the_root_of_its_path()
    {
        var crumbs = PanelText.SplitPath(@"\\nas\media\films\2026");
        Assert.Equal([@"\\nas\media\", @"\\nas\media\films", @"\\nas\media\films\2026"], crumbs.Select(c => c.Path));
    }

    [Fact]
    public void A_server_path_is_split_at_the_slashes()
    {
        var crumbs = PanelText.SplitPath("/www/images");
        Assert.Equal(["/", "www", "images"], crumbs.Select(c => c.Label));
        Assert.Equal(["/", "/www", "/www/images"], crumbs.Select(c => c.Path));
    }

    [Theory]
    [InlineData("")]
    public void Nothing_gives_no_crumbs(string path) => Assert.Empty(PanelText.SplitPath(path));

    [Fact]
    public void Back_and_forward_walk_the_visited_folders()
    {
        var history = new PanelText.History();
        history.Visit("a", StringComparison.Ordinal);
        history.Visit("b", StringComparison.Ordinal);
        history.Visit("c", StringComparison.Ordinal);
        Assert.Equal("b", history.Back());
        Assert.Equal("a", history.Back());
        Assert.False(history.CanGoBack);
        Assert.Equal("b", history.Forward());
        Assert.True(history.CanGoForward);
    }

    [Fact]
    public void Going_somewhere_new_drops_the_forward_list()
    {
        var history = new PanelText.History();
        history.Visit("a", StringComparison.Ordinal);
        history.Visit("b", StringComparison.Ordinal);
        history.Back();
        history.Visit("x", StringComparison.Ordinal);
        Assert.False(history.CanGoForward);
        Assert.Equal("a", history.Back());
    }

    [Fact]
    public void The_folder_already_shown_is_not_added_twice()
    {
        var history = new PanelText.History();
        history.Visit(@"C:\A", StringComparison.OrdinalIgnoreCase);
        history.Visit(@"c:\a", StringComparison.OrdinalIgnoreCase);
        Assert.False(history.CanGoBack);
    }
}
