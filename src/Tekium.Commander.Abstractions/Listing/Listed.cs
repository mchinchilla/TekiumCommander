namespace Tekium.Commander.Abstractions.Listing;

/// <summary>The directory was listed completely. The receiver owns <paramref name="Listing"/>.</summary>
/// <param name="Listing">All entries.</param>
public readonly record struct Listed(DirectoryListing Listing);
