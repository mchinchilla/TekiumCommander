using Tekium.Commander.Abstractions.Viewing;

namespace Tekium.Commander.Core.Search;

/// <summary>Characters of a page drawn one after the other on a line.</summary>
/// <param name="Start">The first, in the page's text.</param>
/// <param name="End">Past the last.</param>
/// <param name="Box">What they cover together.</param>
internal readonly record struct PageTextLine(int Start, int End, PageTextBox Box);
