namespace Tekium.Commander.Core.Diffing;

/// <summary>
/// One run of lines that differ (docs/adr/0064): <paramref name="LeftCount"/> lines of the left file from
/// <paramref name="LeftStart"/> stand where the right file has <paramref name="RightCount"/> lines from
/// <paramref name="RightStart"/>. One count may be zero: lines only deleted or only inserted. Lines from 0.
/// </summary>
internal readonly record struct DiffHunk(int LeftStart, int LeftCount, int RightStart, int RightCount);
