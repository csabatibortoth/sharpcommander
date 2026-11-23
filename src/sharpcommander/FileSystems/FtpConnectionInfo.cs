namespace sharpcommander.FileSystems;

/// <summary>How the connection to an FTP server is protected.</summary>
internal enum FtpSecurity
{
    /// <summary>
    /// Legacy: what versions before 0.2.0.158 saved for "TLS when the server offers it, plain FTP otherwise". That silent
    /// downgrade is gone: it is kept only so that an old settings file still loads, and is used as Explicit TLS
    /// (see <see cref="FtpSecurityPolicy"/>). It is not offered for new connections.
    /// </summary>
    Auto,

    /// <summary>Plain, unencrypted FTP.</summary>
    None,

    /// <summary>FTPS: TLS requested on the normal FTP port.</summary>
    Explicit,

    /// <summary>FTPS: TLS from the first byte (usually port 990).</summary>
    Implicit,
}

/// <summary>A saved FTP connection. The password is deliberately not part of it.</summary>
internal sealed record FtpConnectionInfo(string Host, int Port, string User, FtpSecurity Security)
{
    public const int DefaultPort = 21;

    public override string ToString() => $"{User}@{Host}" + (Port == DefaultPort ? "" : $":{Port}");

    public bool IsSameServer(FtpConnectionInfo other) =>
        Port == other.Port
        && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
        && string.Equals(User, other.User, StringComparison.Ordinal);
}
