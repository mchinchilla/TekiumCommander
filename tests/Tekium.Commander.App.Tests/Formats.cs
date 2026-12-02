using System.Globalization;
using Tekium.Commander.App.Localization;
using Tekium.Commander.App.Panels;

namespace Tekium.Commander.App.Tests;

internal static class Formats
{
    /// <summary>English texts, invariant numbers and collation: results do not depend on the test machine.</summary>
    public static RowFormat Invariant() => new(new Strings(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
