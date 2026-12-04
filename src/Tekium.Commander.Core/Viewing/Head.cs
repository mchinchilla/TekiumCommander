namespace Tekium.Commander.Core.Viewing;

/// <summary>A file's first bytes, read once for every viewer.</summary>
/// <param name="Bytes">Up to <see cref="Abstractions.Viewing.ViewerProbe.HeadLength"/> bytes.</param>
/// <param name="Length">The whole file's length.</param>
internal readonly record struct Head(ReadOnlyMemory<byte> Bytes, long Length);
