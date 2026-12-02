using Tekium.Commander.App.Localization;
using Tekium.Commander.Core.Paths;

namespace Tekium.Commander.App.Panels;

/// <summary>Why a typed address is refused, in the current language: the path bar and the copy target say it alike.</summary>
internal static class AddressProblemText
{
    public static string For(Strings strings, AddressProblem problem, string typed) => problem switch
    {
        AddressProblem.Malformed => strings.AddressMalformed(typed),
        AddressProblem.PasswordInAddress => strings.AddressPasswordInAddress,
        AddressProblem.UnknownScheme => strings.AddressUnknownScheme,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };
}
