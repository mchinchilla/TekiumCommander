namespace Tekium.Commander.Core.Sheets;

/// <summary>Lines <paramref name="First"/> to <paramref name="Last"/>, inclusive, each <paramref name="Size"/> long (0 when hidden).</summary>
internal readonly record struct AxisSpan(int First, int Last, double Size);
