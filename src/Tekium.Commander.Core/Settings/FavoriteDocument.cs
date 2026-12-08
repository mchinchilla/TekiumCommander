namespace Tekium.Commander.Core.Settings;

/// <summary>One entry of the "favorites" array as written (docs/adr/0056). Reading goes element by element.</summary>
internal sealed class FavoriteDocument
{
    public string? Name { get; set; }

    public LocationDocument? Location { get; set; }
}
