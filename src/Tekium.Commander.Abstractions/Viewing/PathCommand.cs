using System.Runtime.InteropServices;

namespace Tekium.Commander.Abstractions.Viewing;

/// <summary>One segment of a <see cref="SlidePath"/>; the points it does not use are 0.</summary>
/// <param name="Verb">What it does.</param>
/// <param name="X1">The point moved or drawn to; for a curve, its first control point.</param>
/// <param name="Y1">The same, down.</param>
/// <param name="X2">A curve's second control point (a quadratic's end).</param>
/// <param name="Y2">The same, down.</param>
/// <param name="X3">A cubic curve's end.</param>
/// <param name="Y3">The same, down.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct PathCommand(PathVerb Verb, double X1, double Y1, double X2 = 0, double Y2 = 0, double X3 = 0, double Y3 = 0);
