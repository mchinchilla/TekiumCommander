namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// Shows files of some kind (text, images, documents) by turning them into a content model the app draws: a viewer
/// never hands the app a control (docs/adr/0035). Registered with <see cref="Modules.IModuleRegistry.AddViewer"/>.
/// </summary>
public interface IFileViewer
{
    /// <summary>
    /// Whether this viewer shows the file, judged from its name and first bytes only: no I/O, no allocation worth
    /// counting. Called for every file the user views, from any thread.
    /// </summary>
    /// <param name="probe">The file's name, length and head.</param>
    /// <returns><see cref="Matched"/> with a confidence on the scale of docs/adr/0035 §3, or <see cref="NoMatch"/>.</returns>
    ViewerMatch Match(ViewerProbe probe);

    /// <summary>Opens the file this viewer matched. The receiver owns the content and disposes it.</summary>
    /// <param name="source">Where the file is, read through its provider; and the probe it matched.</param>
    /// <param name="cancellationToken">Cancels the opening; the result is then <see cref="Listing.Cancelled"/>.</param>
    /// <returns>The content model, or why it could not be opened.</returns>
    ValueTask<OpenViewResult> OpenAsync(ViewerSource source, CancellationToken cancellationToken);
}
