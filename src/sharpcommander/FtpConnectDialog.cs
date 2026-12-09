using sharpcommander.FileSystems;
using sharpcommander.Localization;

namespace sharpcommander;

/// <summary>Asks for the details of an FTP connection, optionally starting from a saved one.</summary>
public partial class FtpConnectDialog : Form
{
    private const string AnonymousUser = "anonymous";

    private sealed record SecurityChoice(FtpSecurity Value, string Text)
    {
        public override string ToString() => Text;
    }

    /// <param name="startBlank">True to enter a new connection; false to start from the most recently used one.</param>
    /// <param name="preselect">A saved connection to start from, instead of the most recent one.</param>
    internal FtpConnectDialog(bool startBlank, FtpConnectionInfo? preselect = null)
    {
        InitializeComponent();
        Localizer.Localize(this);

        // The secure choices first; plain FTP is the last one, and asks for a confirmation every time it is used.
        securityCombo.Items.AddRange(
        [
            new SecurityChoice(FtpSecurity.Explicit, Strings.FtpSecurityExplicit),
            new SecurityChoice(FtpSecurity.Implicit, Strings.FtpSecurityImplicit),
            new SecurityChoice(FtpSecurity.None, Strings.FtpSecurityNone),
        ]);
        securityCombo.SelectedIndex = 0;

        savedCombo.Items.AddRange([.. AppSettings.Current.FtpConnections]);
        savedCombo.Enabled = savedCombo.Items.Count > 0;
        if (preselect is not null && savedCombo.Items.Cast<FtpConnectionInfo>().ToList().FindIndex(preselect.IsSameServer) is >= 0 and var index)
        {
            savedCombo.SelectedIndex = index; // fills the fields
        }
        else if (!startBlank && savedCombo.Items.Count > 0)
        {
            savedCombo.SelectedIndex = 0; // fills the fields
        }
    }

    /// <summary>The connection that was entered. Valid after the dialog returned OK.</summary>
    internal FtpConnectionInfo Connection { get; private set; } =
        new("", FtpConnectionInfo.DefaultPort, AnonymousUser, FtpSecurityPolicy.Default);

    internal string Password => passwordBox.Text;

    internal bool SaveConnection => saveCheck.Checked;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        (hostBox.TextLength == 0 ? hostBox : passwordBox).Select();
    }

    private void savedCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (savedCombo.SelectedItem is not FtpConnectionInfo saved)
        {
            return;
        }

        hostBox.Text = saved.Host;
        portBox.Value = Math.Clamp(saved.Port, portBox.Minimum, portBox.Maximum);
        userBox.Text = saved.User;
        passwordBox.Clear();
        // A connection saved by an earlier version may say Automatic: it is shown as what it is now, Explicit TLS
        var security = FtpSecurityPolicy.Normalize(saved.Security);
        securityCombo.SelectedItem = securityCombo.Items.Cast<SecurityChoice>().First(choice => choice.Value == security);
    }

    private void connectBtn_Click(object? sender, EventArgs e)
    {
        // People paste addresses: accept "ftp://host/" as well as a bare host name.
        string host = hostBox.Text.Trim();
        if (host.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            host = host["ftp://".Length..];
        }
        host = host.TrimEnd('/');

        if (host.Length == 0)
        {
            MessageBox.Show(this, Strings.FtpHostRequired, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            hostBox.Select();
            return;
        }

        var security = ((SecurityChoice)securityCombo.SelectedItem!).Value;
        // Plain FTP sends the user name, the password and every file in the clear. It is never the default and never silent:
        // each connection that uses it has to be confirmed here (the answer is not remembered).
        if (FtpSecurityPolicy.IsPlain(security)
            && MessageBox.Show(this, Strings.FtpPlainWarning(host), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            securityCombo.Select();
            return;
        }

        string user = userBox.Text.Trim();
        Connection = new FtpConnectionInfo(host, (int)portBox.Value, user.Length == 0 ? AnonymousUser : user, security);
        DialogResult = DialogResult.OK;
    }
}
