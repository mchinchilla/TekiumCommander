using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Sftp.Sessions;

/// <summary>Why a server could not be reached: the caller turns it into <see cref="Unavailable"/> for its path.</summary>
internal readonly record struct ConnectRefused(UnavailableReason Reason);
