using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Core.Settings;

/// <summary>
/// One panel's tabs as settings.json keeps them (docs/adr/0041): where each one is, in order, and which one shows.
/// Equal when the same locations are in the same order, whatever list holds them: saving the same tabs writes nothing.
/// </summary>
/// <param name="Locations">At least one.</param>
/// <param name="Current">Index of the tab shown.</param>
internal sealed record SavedTabs(IReadOnlyList<VfsPath> Locations, int Current)
{
    public bool Equals(SavedTabs? other)
    {
        if (other is null || other.Current != Current || other.Locations.Count != Locations.Count)
        {
            return false;
        }

        for (int i = 0; i < Locations.Count; i++)
        {
            if (Locations[i] != other.Locations[i])
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Current);
        foreach (VfsPath location in Locations)
        {
            hash.Add(location);
        }

        return hash.ToHashCode();
    }
}
