using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Tekium.Commander.App.Tests.Operations;

/// <summary>Tests that set the SFTP plugin's environment variables run one at a time: the variables are per process.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "xUnit requires collection definitions to be public.")]
public sealed class SftpEnvironment
{
    public const string Name = "SFTP environment";
}
