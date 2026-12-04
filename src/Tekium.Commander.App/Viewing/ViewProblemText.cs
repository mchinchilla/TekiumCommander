using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.Viewing;

/// <summary>Why a file cannot be viewed, or stopped being readable, in the user's language (docs/adr/0035).</summary>
internal static class ViewProblemText
{
    public static string Unreadable(Strings strings, UnreadableReason reason) => reason switch
    {
        UnreadableReason.Damaged => strings.ErrorUnreadableDamaged,
        UnreadableReason.Encrypted => strings.ErrorUnreadableEncrypted,
        UnreadableReason.Unsupported => strings.ErrorUnreadableUnsupported,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    public static string Unavailable(Strings strings, UnavailableReason reason) => reason switch
    {
        UnavailableReason.Unreachable => strings.ErrorUnavailableUnreachable,
        UnavailableReason.AuthenticationFailed => strings.ErrorUnavailableAuthenticationFailed,
        UnavailableReason.HostKeyDeclined => strings.ErrorUnavailableHostKeyDeclined,
        UnavailableReason.HostKeyChanged => strings.ErrorUnavailableHostKeyChanged,
        UnavailableReason.ConnectionLost => strings.ErrorUnavailableConnectionLost,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };
}
