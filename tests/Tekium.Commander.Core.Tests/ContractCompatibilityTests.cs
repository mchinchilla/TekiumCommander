using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Core.Tests;

/// <summary>Which plugin contract versions a host loads (docs/adr/0007).</summary>
public sealed class ContractCompatibilityTests
{
    [Theory]
    [InlineData(0, 4, 0, 4, true)]
    [InlineData(0, 3, 0, 4, false)]   // before 1.0 every minor may break: exact match only
    [InlineData(0, 5, 0, 4, false)]
    [InlineData(1, 0, 1, 2, true)]    // from 1.0 a minor only adds: older plugins still load
    [InlineData(1, 2, 1, 2, true)]
    [InlineData(1, 3, 1, 2, false)]   // built against something this host does not have
    [InlineData(1, 2, 2, 0, false)]   // another major: a union may have gained a case
    [InlineData(2, 0, 1, 9, false)]
    public void APluginLoadsOnlyAgainstAContractItWasBuiltFor(int pluginMajor, int pluginMinor, int hostMajor, int hostMinor, bool loads) =>
        Assert.Equal(loads, ContractCompatibility.Accepts(hostMajor, hostMinor, pluginMajor, pluginMinor));
}
