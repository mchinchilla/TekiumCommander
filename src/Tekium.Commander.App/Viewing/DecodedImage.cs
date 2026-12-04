using Avalonia.Media.Imaging;

namespace Tekium.Commander.App.Viewing;

/// <summary>The image decoded, at full size or reduced to fit the decoding budget.</summary>
/// <param name="Bitmap">The pixels as stored, before the orientation is applied; the receiver disposes it.</param>
internal readonly record struct DecodedImage(Bitmap Bitmap);
