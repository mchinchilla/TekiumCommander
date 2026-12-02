namespace Tekium.Commander.Plugin.Sftp.Files;

/// <summary>The kinds of failure SSH.NET reports, before each call turns them into its own result.</summary>
internal enum SftpFault
{
    /// <summary>The server said no such file.</summary>
    NotFound,

    /// <summary>The server said permission denied.</summary>
    Denied,

    /// <summary>The server's catch-all: SFTP v3 says only "failure". The caller asks the server what it meant.</summary>
    Failure,

    /// <summary>The connection is gone or timed out.</summary>
    Lost,

    /// <summary>The caller cancelled.</summary>
    Cancelled,
}
