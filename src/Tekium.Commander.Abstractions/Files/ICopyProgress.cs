namespace Tekium.Commander.Abstractions.Files;

/// <summary>Receives bytes copied as a copy advances. Called on the copying thread: keep it cheap.</summary>
public interface ICopyProgress
{
    /// <summary>Reports bytes copied since the last call.</summary>
    /// <param name="bytes">Bytes copied.</param>
    void Advance(long bytes);
}
