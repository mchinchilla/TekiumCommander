using Tekium.Commander.Abstractions.Files;
using Tekium.Commander.App.Localization;

namespace Tekium.Commander.App.Panels;

/// <summary>Why a location is out of reach, in the current language: the panel and the copy target say it alike.</summary>
internal static class UnavailableText
{
    public static string For(Strings strings, UnavailableReason reason) => reason switch
    {
        UnavailableReason.Unreachable => strings.PanelErrorUnavailableUnreachable,
        UnavailableReason.AuthenticationFailed => strings.PanelErrorUnavailableAuthenticationFailed,
        UnavailableReason.HostKeyDeclined => strings.PanelErrorUnavailableHostKeyDeclined,
        UnavailableReason.HostKeyChanged => strings.PanelErrorUnavailableHostKeyChanged,
        UnavailableReason.ConnectionLost => strings.PanelErrorUnavailableConnectionLost,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };
}
