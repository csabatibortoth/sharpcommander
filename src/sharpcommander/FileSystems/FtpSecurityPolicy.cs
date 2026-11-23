using FluentFTP;

namespace sharpcommander.FileSystems;

/// <summary>
/// What each <see cref="FtpSecurity"/> choice means on the wire. Kept apart from the form and the connection so that the rules
/// can be tested without a server and without Windows Forms.
/// </summary>
internal static class FtpSecurityPolicy
{
    /// <summary>The security of a new connection: TLS on the normal port, certificate checked.</summary>
    public const FtpSecurity Default = FtpSecurity.Explicit;

    /// <summary>
    /// The encryption FluentFTP is told to use. There is no mode that tries TLS and then goes on without it:
    /// the old <see cref="FtpSecurity.Auto"/> (saved by earlier versions) is read as Explicit TLS, so a server without TLS
    /// is refused instead of receiving the password in the clear.
    /// </summary>
    public static FtpEncryptionMode ModeFor(FtpSecurity security) => security switch
    {
        FtpSecurity.None => FtpEncryptionMode.None,
        FtpSecurity.Implicit => FtpEncryptionMode.Implicit,
        _ => FtpEncryptionMode.Explicit,
    };

    /// <summary>True when user name, password and files travel unencrypted. Only an explicit choice may lead to this.</summary>
    public static bool IsPlain(FtpSecurity security) => ModeFor(security) == FtpEncryptionMode.None;

    /// <summary>The value to save and show: the legacy Automatic becomes Explicit TLS.</summary>
    public static FtpSecurity Normalize(FtpSecurity security) => security == FtpSecurity.Auto ? FtpSecurity.Explicit : security;

    /// <summary>The connection as it is used now (a saved one from an earlier version may carry the legacy Automatic).</summary>
    public static FtpConnectionInfo Normalize(FtpConnectionInfo connection) =>
        connection.Security == FtpSecurity.Auto ? connection with { Security = FtpSecurity.Explicit } : connection;
}
