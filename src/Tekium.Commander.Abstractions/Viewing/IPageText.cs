namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>
/// The text of a document's pages, with where each character is drawn (docs/adr/0061): what the viewer searches and
/// marks. Optional: an <see cref="IPageDocument"/> that also implements it can be searched; one that does not still
/// shows its pages. Calls may come from several threads; the document serializes them.
/// </summary>
public interface IPageText
{
    /// <summary>The text of page <paramref name="index"/>, from 0. May block the calling thread: call it off the UI thread.</summary>
    /// <param name="index">The page, from 0.</param>
    /// <param name="cancellationToken">Cancels before reading starts; the result is then <see cref="Listing.Cancelled"/>.</param>
    ValueTask<PageTextResult> ReadTextAsync(int index, CancellationToken cancellationToken);
}
