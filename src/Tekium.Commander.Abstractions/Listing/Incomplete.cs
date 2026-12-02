namespace Tekium.Commander.Abstractions.Listing;

/// <summary>
/// Reading stopped part-way (e.g. the volume went away). The receiver owns <paramref name="Listing"/>, which holds
/// the entries read before the error; the panel must show that the list is partial.
/// </summary>
/// <param name="Listing">Entries read before the error.</param>
/// <param name="NativeErrorCode">errno on Unix, Win32 error on Windows.</param>
public readonly record struct Incomplete(DirectoryListing Listing, int NativeErrorCode);
