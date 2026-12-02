using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>
/// Classes with tests that bound process-wide allocation (<see cref="GC.GetTotalAllocatedBytes(bool)"/>): they run
/// alone, or another class running in parallel would count against them.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "xUnit requires public collection definitions (xUnit1027).")]
public sealed class ProcessAllocations
{
    public const string Name = "Process allocations";
}
