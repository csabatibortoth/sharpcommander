using System.ComponentModel;
using System.Diagnostics;
using sharpcommander.FileSystems;
using sharpcommander.Localization;
using sharpcommander.Operations;

namespace sharpcommander;

/// <summary>
/// One file panel: a header (where am I: locations, back / forward / up, breadcrumbs), the file list and a status line.
/// It browses a folder of the local disks or of an FTP server. Built in code, so there is no designer file (SCM-10).
/// </summary>
internal sealed class FilePanel : UserControl
{
    private const int FolderImage = 0;
    private const int FileImage = 1;

    /// <summary>One entry of the location list.</summary>
    private sealed record Place(string Text, string? LocalPath, FtpConnectionInfo? Ftp)
    {
        public override string ToString() => Text;
    }

    private readonly Panel accentEdge = new() { Dock = DockStyle.Left };
    private readonly ComboBox locationBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Button backButton = new() { Text = "\u2039" };
    private readonly Button forwardButton = new() { Text = "\u203A" };
    private readonly Button upButton = new() { Text = "\u2191" };
    private readonly Panel pathHost = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel crumbBar = new()
    {
        Dock = DockStyle.Fill,
        WrapContents = false,
        FlowDirection = FlowDirection.LeftToRight,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
    };
    private readonly TextBox pathBox = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Label infoLabel = new() { Dock = DockStyle.Fill, AutoEllipsis = true, AutoSize = false, UseMnemonic = false };
    private readonly ListView listView = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        GridLines = false,
        CheckBoxes = true,
        HideSelection = false,
    };
    private readonly Label statusLabel = new() { Dock = DockStyle.Bottom, AutoEllipsis = true, AutoSize = false, UseMnemonic = false };
    private readonly ImageList images = new();
    private readonly ToolTip tips = new();
    private readonly ColumnHeader nameCol = new() { Width = 220 };
    private readonly ColumnHeader extensionCol = new() { Width = 60 };
    private readonly ColumnHeader sizeCol = new() { Width = 80, TextAlign = HorizontalAlignment.Right };
    private readonly ColumnHeader dateCol = new() { Width = 130 };

    private IFileSystem fileSystem = LocalFileSystem.Instance;
    private string currentPath = "";
    private PanelText.History history = new();

    // Listings are loaded in the background; only the answer to the latest request is shown.
    private int loadVersion;
    private string? searchPattern;
    private int searchCount;
    private bool updatingLocations;
    private bool active;

    // The row under the first click of a double click, and whether it was checked then.
    private ListViewItem? clickedRow;
    private bool clickedRowWasChecked;

    public FilePanel()
    {
        images.ImageSize = new Size(16, 16);
        images.ColorDepth = ColorDepth.Depth32Bit;
        images.Images.Add("folder", Properties.Resources.folder);
        images.Images.Add("file", Properties.Resources.documents);
        listView.SmallImageList = images;
        listView.Columns.AddRange([nameCol, extensionCol, sizeCol, dateCol]);

        foreach (Button button in new[] { backButton, forwardButton, upButton })
        {
            button.Margin = new Padding(0, 0, 2, 0);
            button.AutoSize = true;
            button.MinimumSize = new Size(button.Height, 0);
            button.UseVisualStyleBackColor = true;
        }

        BuildLayout();

        locationBox.SelectedIndexChanged += async (_, _) => await OnLocationChosenAsync();
        backButton.Click += async (_, _) => await GoBackAsync();
        forwardButton.Click += async (_, _) => await GoForwardAsync();
        upButton.Click += async (_, _) => await GoToParentAsync();
        pathHost.Click += (_, _) => BeginPathEdit();
        crumbBar.Click += (_, _) => BeginPathEdit();
        pathHost.SizeChanged += (_, _) => RebuildCrumbs();
        pathBox.KeyDown += PathBox_KeyDown;
        pathBox.LostFocus += (_, _) => EndPathEdit();

        listView.KeyDown += ListView_KeyDown;
        listView.KeyPress += ListView_KeyPress;
        listView.MouseDown += ListView_MouseDown;
        listView.MouseDoubleClick += ListView_MouseDoubleClick;
        listView.ItemChecked += (_, _) => UpdateStatus();
        listView.SelectedIndexChanged += (_, _) => UpdateStatus();
        Enter += (_, _) => Activated?.Invoke(this, EventArgs.Empty);

        ApplyLocalization();
        SetActive(false);
        RebuildLocations();
        UpdateButtons();
    }

    #region Events and state

    /// <summary>Raised when the focus enters the panel: it is now the one the commands work on.</summary>
    public event EventHandler? Activated;

    /// <summary>Raised when a saved FTP connection is chosen in the location list (the password has to be asked for).</summary>
    internal event Action<FtpConnectionInfo>? ConnectRequested;

    /// <summary>What this panel is browsing.</summary>
    internal IFileSystem FileSystem => fileSystem;

    /// <summary>The folder shown in this panel.</summary>
    public string CurrentPath => currentPath;

    /// <summary>True while the panel shows an FTP server.</summary>
    public bool IsRemote => !fileSystem.IsLocal;

    /// <summary>The items to work on: the checked ones, or the selected ones when nothing is checked.</summary>
    internal IReadOnlyList<FileEntry> GetTargets()
    {
        var rows = listView.CheckedItems.Count > 0
            ? listView.CheckedItems.Cast<ListViewItem>()
            : listView.SelectedItems.Cast<ListViewItem>();
        return [.. rows.Select(row => row.Tag).OfType<FileEntry>()];
    }

    /// <summary>Checks every item of the list.</summary>
    public void CheckAll()
    {
        listView.BeginUpdate();
        foreach (ListViewItem row in listView.Items)
        {
            row.Checked = row.Tag is FileEntry;
        }
        listView.EndUpdate();
    }

    /// <summary>Puts the keyboard focus on the file list.</summary>
    public void FocusList() => listView.Focus();

    /// <summary>Marks this panel as the active one: a 3 px accent edge and a bold current folder.</summary>
    public void SetActive(bool isActive)
    {
        active = isActive;
        accentEdge.BackColor = isActive ? SystemColors.Highlight : SystemColors.Control;
        RebuildCrumbs();
    }

    #endregion

    #region Layout

    private void BuildLayout()
    {
        // Row 1: location list, back / forward / up, breadcrumbs. Row 2: what the place is (free space, encryption).
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 5,
            RowCount = 2,
            Padding = new Padding(2),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        locationBox.Margin = new Padding(0, 0, 4, 0);
        pathHost.Margin = new Padding(4, 0, 0, 0);
        pathHost.Height = locationBox.PreferredHeight;
        pathHost.Controls.Add(pathBox);
        pathHost.Controls.Add(crumbBar);

        header.Controls.Add(locationBox, 0, 0);
        header.Controls.Add(backButton, 1, 0);
        header.Controls.Add(forwardButton, 2, 0);
        header.Controls.Add(upButton, 3, 0);
        header.Controls.Add(pathHost, 4, 0);
        header.Controls.Add(infoLabel, 0, 1);
        header.SetColumnSpan(infoLabel, 5);
        infoLabel.Height = infoLabel.PreferredHeight + 4;
        infoLabel.TextAlign = ContentAlignment.MiddleLeft;

        statusLabel.Height = statusLabel.PreferredHeight + 6;
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.Padding = new Padding(2, 0, 2, 0);

        // The control added last is docked first: edge, header, status line, then the list takes the rest.
        Controls.Add(listView);
        Controls.Add(statusLabel);
        Controls.Add(header);
        Controls.Add(accentEdge);
        accentEdge.Width = 3;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        accentEdge.Width = LogicalToDeviceUnits(3);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        accentEdge.Width = LogicalToDeviceUnits(3);
    }

    #endregion

    #region Localization

    public void ApplyLocalization()
    {
        nameCol.Text = Strings.PanelName;
        extensionCol.Text = Strings.PanelExt;
        sizeCol.Text = Strings.PanelSize;
        dateCol.Text = Strings.PanelModified;

        // What a screen reader says for each control; the buttons show only a symbol.
        locationBox.AccessibleName = Strings.PanelLocation;
        pathBox.AccessibleName = Strings.PanelPath;
        crumbBar.AccessibleName = Strings.PanelPathBar;
        listView.AccessibleName = Strings.PanelFiles;
        foreach (var (button, text) in new[] { (backButton, Strings.PanelBack), (forwardButton, Strings.PanelForward), (upButton, Strings.PanelUp) })
        {
            button.AccessibleName = text;
            tips.SetToolTip(button, text);
        }
        tips.SetToolTip(locationBox, Strings.PanelLocation);

        RebuildLocations();
        UpdateInfo();
        UpdateStatus();
        if (listView.Items.Count > 0 && listView.Items[0].Tag is null)
        {
            listView.Items[0].Text = Strings.PanelParent;
        }
    }

    #endregion

    #region Locations

    /// <summary>Drives, the home folder, documents and the saved FTP connections; the place the panel is at is chosen.</summary>
    private void RebuildLocations()
    {
        updatingLocations = true;
        try
        {
            locationBox.BeginUpdate();
            locationBox.Items.Clear();
            foreach (string drive in Directory.GetLogicalDrives())
            {
                locationBox.Items.Add(new Place(drive, drive, null));
            }
            locationBox.Items.Add(new Place(Strings.PanelHome, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null));
            locationBox.Items.Add(new Place(Strings.PanelDocuments, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), null));

            var saved = AppSettings.Current.FtpConnections;
            foreach (FtpConnectionInfo connection in saved)
            {
                locationBox.Items.Add(new Place(Strings.PanelFtp(connection.ToString()), null, connection));
            }
            // A server that was typed in but not saved is still where this panel is.
            if (fileSystem is FtpFileSystem { Connection: var open } && !saved.Any(open.IsSameServer))
            {
                locationBox.Items.Add(new Place(Strings.PanelFtp(open.ToString()), null, open));
            }

            locationBox.SelectedIndex = FindLocationIndex();
        }
        finally
        {
            locationBox.EndUpdate();
            updatingLocations = false;
        }
    }

    private int FindLocationIndex()
    {
        var items = locationBox.Items.Cast<Place>().ToList();
        if (fileSystem is FtpFileSystem { Connection: var open })
        {
            return items.FindIndex(item => item.Ftp is { } ftp && ftp.IsSameServer(open));
        }
        // Prefer the drive the folder is on; the home and documents entries are shortcuts, not places.
        string root = Path.GetPathRoot(currentPath) ?? "";
        return items.FindIndex(item => item.LocalPath is { } p && string.Equals(p, root, StringComparison.OrdinalIgnoreCase));
    }

    private async Task OnLocationChosenAsync()
    {
        if (updatingLocations || locationBox.SelectedItem is not Place location)
        {
            return;
        }

        if (location.Ftp is { } connection)
        {
            ConnectRequested?.Invoke(connection);
            SelectCurrentLocation(); // the connection is made (or not) by the main window; show where we really are
        }
        else if (location.LocalPath is { } path)
        {
            await GoToLocalAsync(path);
        }
    }

    private void SelectCurrentLocation()
    {
        updatingLocations = true;
        locationBox.SelectedIndex = FindLocationIndex();
        updatingLocations = false;
    }

    #endregion

    #region Loading

    /// <summary>Reloads the current folder (and leaves a search result list).</summary>
    public Task<bool> RefreshAsync() => LoadAsync(fileSystem, currentPath);

    /// <summary>Shows another folder of the current file system.</summary>
    public Task<bool> NavigateAsync(string path) => LoadAsync(fileSystem, path);

    /// <summary>Shows a folder of the local disks, leaving an FTP server if one was open.</summary>
    public async Task GoToLocalAsync(string path)
    {
        await SwitchAsync(LocalFileSystem.Instance, path);
        SelectCurrentLocation(); // also puts the box back where we really are when the folder could not be opened
    }

    /// <summary>Shows a folder of an FTP server. The panel takes over (and later disposes) <paramref name="remote"/>.</summary>
    internal async Task<bool> ConnectAsync(IFileSystem remote, string path)
    {
        if (!await SwitchAsync(remote, path))
        {
            return false;
        }
        RebuildLocations();
        return true;
    }

    /// <summary>Closes the FTP connection and goes back to the local disks.</summary>
    public async Task DisconnectAsync()
    {
        await GoToLocalAsync(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\");
        RebuildLocations();
    }

    private async Task<bool> SwitchAsync(IFileSystem target, string path)
    {
        IFileSystem previous = fileSystem;
        if (!await LoadAsync(target, path))
        {
            return false;
        }
        if (!ReferenceEquals(previous, fileSystem))
        {
            previous.Dispose();
        }
        return true;
    }

    /// <summary>Lists <paramref name="path"/> and, only if that worked, makes it the current folder.</summary>
    private async Task<bool> LoadAsync(IFileSystem target, string path)
    {
        int version = ++loadVersion;
        listView.UseWaitCursor = true;
        try
        {
            IReadOnlyList<FileEntry> entries;
            try
            {
                entries = await Task.Run(() => target.List(path));
            }
            catch (Exception ex) when (FileSystemErrors.IsExpected(ex))
            {
                if (version == loadVersion && !IsDisposed)
                {
                    MessageBox.Show(this, ex is UnauthorizedAccessException ? Strings.AccessDenied : FileSystemErrors.Describe(ex));
                }
                return false;
            }

            if (version != loadVersion || IsDisposed)
            {
                return false; // the user has moved on in the meantime
            }

            if (!ReferenceEquals(fileSystem, target))
            {
                history = new PanelText.History(); // paths of another server mean nothing here
            }
            fileSystem = target;
            currentPath = path;
            searchPattern = null;
            history.Visit(path, target.PathComparison);
            ShowEntries(entries);
            RebuildCrumbs();
            UpdateInfo();
            UpdateButtons();
            return true;
        }
        finally
        {
            if (version == loadVersion && !IsDisposed)
            {
                listView.UseWaitCursor = false;
            }
        }
    }

    /// <summary>Replaces the listing with search results; the first row leads back to the folder.</summary>
    internal void ShowSearchResults(IReadOnlyList<FileEntry> results, string pattern)
    {
        loadVersion++;
        searchPattern = pattern;
        searchCount = results.Count;
        ShowEntries(results);
        UpdateInfo();
    }

    private void ShowEntries(IReadOnlyList<FileEntry> entries)
    {
        var rows = new ListViewItem[entries.Count + 1];
        rows[0] = new ListViewItem(Strings.PanelParent); // the ".." row: Tag stays null
        for (int i = 0; i < entries.Count; i++)
        {
            rows[i + 1] = CreateRow(entries[i]);
        }

        // One batch instead of a repaint per row.
        listView.BeginUpdate();
        listView.Items.Clear();
        listView.Items.AddRange(rows);
        listView.EndUpdate();
        UpdateStatus();
    }

    private static ListViewItem CreateRow(FileEntry entry)
    {
        string name = entry.Name;
        string type = "";
        string size = "";
        if (!entry.IsDirectory)
        {
            type = Path.GetExtension(entry.Name);
            name = type.Length < name.Length ? name[..^type.Length] : name; // ".gitignore" keeps its name
            type = type.TrimStart('.');
            size = PanelText.FormatSize(entry.Size);
        }
        else
        {
            size = "<DIR>";
        }
        string date = entry.Modified == default ? "" : entry.Modified.ToString("g");

        return new ListViewItem([name, type, size, date])
        {
            Tag = entry,
            ImageIndex = entry.IsDirectory ? FolderImage : FileImage,
        };
    }

    #endregion

    #region Header and status

    /// <summary>The folder above the current one; null for a root, and before the first folder has been loaded (empty path).</summary>
    private string? ParentOfCurrent() => currentPath.Length == 0 ? null : fileSystem.GetParent(currentPath);

    private void UpdateButtons()
    {
        backButton.Enabled = history.CanGoBack;
        forwardButton.Enabled = history.CanGoForward;
        upButton.Enabled = ParentOfCurrent() is not null;
    }

    /// <summary>The second header line: free space of a local disk, or the lock and the encryption of a server.</summary>
    private void UpdateInfo()
    {
        if (searchPattern is not null)
        {
            infoLabel.Text = Strings.PanelSearchResults(searchPattern, searchCount);
            infoLabel.Font = Font;
            return;
        }

        if (fileSystem is FtpFileSystem { Connection: var connection })
        {
            bool plain = FtpSecurityPolicy.IsPlain(connection.Security);
            infoLabel.Text = plain
                ? "\U0001F513 " + Strings.PanelNotEncrypted(connection.User)
                : "\U0001F512 " + Strings.PanelEncrypted(SecurityName(connection.Security), connection.User);
            // Plain FTP is said in words and set in bold: the meaning never rests on colour or on the symbol.
            infoLabel.Font = plain ? new Font(Font, FontStyle.Bold) : Font;
            return;
        }

        infoLabel.Font = Font;
        infoLabel.Text = "";
        try
        {
            if (Path.GetPathRoot(currentPath) is { Length: > 0 } root && new DriveInfo(root) is { IsReady: true } drive)
            {
                infoLabel.Text = Strings.PanelFree(PanelText.FormatSize(drive.AvailableFreeSpace), PanelText.FormatSize(drive.TotalSize));
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // A share or a drive without that information: the line stays empty.
        }
    }

    private static string SecurityName(FtpSecurity security) => FtpSecurityPolicy.Normalize(security) switch
    {
        FtpSecurity.Implicit => "Implicit TLS",
        _ => "Explicit TLS",
    };

    /// <summary>"2 of 34 selected · 1,3 MB", or the totals when nothing is selected.</summary>
    private void UpdateStatus()
    {
        var all = listView.Items.Cast<ListViewItem>().Select(row => row.Tag).OfType<FileEntry>().ToList();
        var chosen = GetTargets();
        statusLabel.Text = chosen.Count > 0
            ? Strings.PanelSelected(chosen.Count, all.Count, PanelText.FormatSize(chosen.Where(e => !e.IsDirectory).Sum(e => e.Size)))
            : Strings.PanelTotal(all.Count, PanelText.FormatSize(all.Where(e => !e.IsDirectory).Sum(e => e.Size)));
    }

    #endregion

    #region Breadcrumbs

    /// <summary>One button per folder of the path; when the path is too long for the header the first ones are folded into "...".</summary>
    private void RebuildCrumbs()
    {
        if (pathBox.Visible || pathHost.Width <= 0)
        {
            return;
        }

        var crumbs = PanelText.SplitPath(currentPath);
        crumbBar.SuspendLayout();
        foreach (Control old in crumbBar.Controls.Cast<Control>().ToList())
        {
            crumbBar.Controls.Remove(old);
            old.Dispose();
        }

        // Start with all of them and drop from the left until the tail fits.
        int first = 0;
        while (first < crumbs.Count - 1 && CrumbsWidth(crumbs, first) > pathHost.Width)
        {
            first++;
        }

        if (first > 0)
        {
            crumbBar.Controls.Add(MakeCrumb("\u2026", crumbs[first - 1].Path, Strings.PanelMoreFolders, bold: false));
        }
        for (int i = first; i < crumbs.Count; i++)
        {
            bool last = i == crumbs.Count - 1;
            if (i > first || first > 0)
            {
                crumbBar.Controls.Add(MakeSeparator());
            }
            crumbBar.Controls.Add(MakeCrumb(crumbs[i].Label, crumbs[i].Path, crumbs[i].Path, bold: last && active));
        }
        crumbBar.ResumeLayout();
    }

    private int CrumbsWidth(IReadOnlyList<Crumb> crumbs, int first)
    {
        int width = first > 0 ? TextRenderer.MeasureText("\u2026", Font).Width + 12 : 0;
        for (int i = first; i < crumbs.Count; i++)
        {
            width += TextRenderer.MeasureText(crumbs[i].Label, new Font(Font, FontStyle.Bold)).Width + 12 + 14;
        }
        return width;
    }

    private Label MakeSeparator() => new()
    {
        Text = "\u203A",
        AutoSize = true,
        Margin = new Padding(0, 4, 0, 0),
        ForeColor = SystemColors.GrayText,
    };

    private Button MakeCrumb(string label, string path, string accessibleName, bool bold)
    {
        var button = new Button
        {
            Text = label,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            Margin = Padding.Empty,
            UseMnemonic = false,
            Font = bold ? new Font(Font, FontStyle.Bold) : Font,
            AccessibleName = accessibleName,
            TabStop = true,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (_, _) => await NavigateAsync(path);
        return button;
    }

    /// <summary>Shows the path as text to type or paste (a click on the bar, or Ctrl+L).</summary>
    public void BeginPathEdit()
    {
        pathBox.Text = currentPath;
        pathBox.Visible = true;
        crumbBar.Visible = false;
        pathBox.Focus();
        pathBox.SelectAll();
    }

    private void EndPathEdit()
    {
        if (!pathBox.Visible)
        {
            return;
        }
        pathBox.Visible = false;
        crumbBar.Visible = true;
        RebuildCrumbs();
    }

    private async void PathBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            EndPathEdit();
            listView.Focus();
        }
        else if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            string typed = pathBox.Text.Trim();
            EndPathEdit();
            listView.Focus();
            if (typed.Length > 0 && ResolveTyped(typed) is { } path)
            {
                await NavigateAsync(path);
            }
        }
    }

    /// <summary>A typed path: absolute as it is, relative below the folder shown. Null when it cannot be a path.</summary>
    private string? ResolveTyped(string typed)
    {
        if (!fileSystem.IsLocal)
        {
            return typed.StartsWith('/') ? typed : fileSystem.Combine(currentPath, typed);
        }

        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(typed), currentPath);
        }
        catch (Exception ex) when (FileSystemErrors.IsExpected(ex))
        {
            MessageBox.Show(this, ex.Message);
            return null;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.L:
                BeginPathEdit();
                return true;
            case Keys.Alt | Keys.Left:
                _ = GoBackAsync();
                return true;
            case Keys.Alt | Keys.Right:
                _ = GoForwardAsync();
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    #endregion

    #region History

    private async Task GoBackAsync()
    {
        if (history.Back() is { } path && !await NavigateAsync(path))
        {
            history.Forward(); // the folder could not be opened: stay where we were in the history
        }
        UpdateButtons();
    }

    private async Task GoForwardAsync()
    {
        if (history.Forward() is { } path && !await NavigateAsync(path))
        {
            history.Back();
        }
        UpdateButtons();
    }

    #endregion

    #region Opening items

    /// <summary>Enters the selected folder, opens the selected file, or goes up for the first ("..") row.</summary>
    public async void ActivateSelected()
    {
        ListViewItem? row = listView.SelectedItems.Count > 0 ? listView.SelectedItems[0] : listView.FocusedItem;
        switch (row?.Tag)
        {
            case FileEntry { IsDirectory: true } folder:
                await NavigateAsync(folder.FullPath);
                break;
            case FileEntry file:
                OpenFile(file, inEditor: false);
                break;
            default:
                if (row is not null)
                {
                    await GoToParentAsync();
                }
                break;
        }
    }

    private async Task GoToParentAsync()
    {
        if (searchPattern is not null)
        {
            await RefreshAsync();
        }
        else if (ParentOfCurrent() is { } parent)
        {
            await NavigateAsync(parent);
        }
    }

    /// <summary>
    /// Opens a file: text files (or anything when <paramref name="inEditor"/> is set) in the built-in
    /// editor, the rest with the application Windows associates with it. Files on a server are
    /// downloaded to a temporary folder first, so changes made to them are not sent back.
    /// </summary>
    internal void OpenFile(FileEntry file, bool inEditor)
    {
        string path = file.FullPath;
        if (!fileSystem.IsLocal)
        {
            string folder = Path.Combine(TempFile.Folder, Guid.NewGuid().ToString("N"));
            IFileSystem source = fileSystem;
            if (!ProcessForm.Run(this, file.Name, context =>
                    FileOperations.Transfer(context, source, [file], LocalFileSystem.Instance, folder, move: false)))
            {
                return;
            }
            path = Path.Combine(folder, file.Name);
        }

        try
        {
            if (inEditor || Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            {
                new BuiltInTextEditor(path).Show();
            }
            else
            {
                // UseShellExecute defaults to false on modern .NET; it is required to open
                // documents with their associated application.
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is Win32Exception || FileSystemErrors.IsExpected(ex))
        {
            MessageBox.Show(this, ex.Message);
        }
    }

    #endregion

    #region List input

    private void ListView_MouseDoubleClick(object? sender, MouseEventArgs e)
    {
        // A double click also toggles the check box of the row; the click was meant to open it.
        if (clickedRow is not null && clickedRow.ListView == listView)
        {
            clickedRow.Checked = clickedRowWasChecked;
        }
        ActivateSelected();
    }

    private void ListView_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Clicks == 1)
        {
            clickedRow = listView.GetItemAt(e.X, e.Y);
            clickedRowWasChecked = clickedRow?.Checked ?? false;
        }
    }

    private void ListView_KeyPress(object? sender, KeyPressEventArgs e)
    {
        if (e.KeyChar == (char)Keys.Enter)
        {
            e.Handled = true;
            ActivateSelected();
        }
    }

    private async void ListView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Back)
        {
            e.Handled = true;
            await GoToParentAsync();
        }
    }

    #endregion

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            loadVersion++;
            fileSystem.Dispose();
            images.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
