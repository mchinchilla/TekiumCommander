namespace Tekium.Commander.Operations.Comparing;

/// <summary>Both files hold the same bytes, read to the end of each.</summary>
/// <param name="Length">Bytes in each.</param>
internal readonly record struct SameContent(long Length);
