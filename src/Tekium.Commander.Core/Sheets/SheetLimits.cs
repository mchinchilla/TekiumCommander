namespace Tekium.Commander.Core.Sheets;

/// <summary>How far a sheet reaches: 1,048,576 rows of 16,384 columns, counted from 0.</summary>
internal static class SheetLimits
{
    public const int MaxRow = 1_048_575;
    public const int MaxColumn = 16_383;
}
