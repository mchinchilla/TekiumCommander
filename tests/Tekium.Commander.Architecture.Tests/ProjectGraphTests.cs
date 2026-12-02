using Xunit;

namespace Tekium.Commander.Architecture.Tests;

/// <summary>
/// Golden rule (PLAN.md §2) and CLAUDE.md invariants 5 and 6, checked against the declared project graph.
/// </summary>
public sealed class ProjectGraphTests
{
    private const string Abstractions = "Tekium.Commander.Abstractions";

    [Fact]
    public void AbstractionsReferencesNothing()
    {
        ProjectFile project = Repository.Source(Abstractions);
        Assert.Empty(project.ProjectReferences);
        Assert.Empty(project.PackageReferences);
    }

    [Fact]
    public void CoreReferencesOnlyAbstractions()
    {
        ProjectFile project = Repository.Source("Tekium.Commander.Core");
        Assert.All(project.ProjectReferences, name => Assert.Equal(Abstractions, name));
        Assert.Empty(project.PackageReferences);
    }

    [Fact]
    public void OperationsReferencesOnlyAbstractionsAndCore()
    {
        ProjectFile project = Repository.Source("Tekium.Commander.Operations");
        Assert.All(project.ProjectReferences, name => Assert.Contains(name, new[] { Abstractions, "Tekium.Commander.Core" }));
        Assert.Empty(project.PackageReferences);
    }

    [Fact]
    public void AppDoesNotReferenceConcreteAdapters()
    {
        ProjectFile app = Repository.Source("Tekium.Commander.App");
        Assert.DoesNotContain("Tekium.Commander.FileSystem", app.ProjectReferences);
        Assert.DoesNotContain(app.ProjectReferences, name => name.StartsWith("Tekium.Commander.Plugin.", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyTheHostReferencesConcreteAdapters()
    {
        foreach (ProjectFile project in Repository.AllSources())
        {
            if (project.Name == "Tekium.Commander.Host")
            {
                continue;
            }

            Assert.DoesNotContain("Tekium.Commander.FileSystem", project.ProjectReferences);
            Assert.DoesNotContain(project.ProjectReferences, name => name.StartsWith("Tekium.Commander.Plugin.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void PluginsReferenceOnlyTheContract()
    {
        // A plugin sees the host only through the contract; anything else would load a second copy into its context.
        ProjectFile[] plugins = Repository.Plugins();
        Assert.NotEmpty(plugins);
        foreach (ProjectFile plugin in plugins)
        {
            Assert.All(plugin.ProjectReferences, name => Assert.Equal(Abstractions, name));
        }
    }

    [Fact]
    public void ThePluginHostReferencesOnlyTheContractAndCore()
    {
        ProjectFile project = Repository.Source("Tekium.Commander.Plugins");
        Assert.All(project.ProjectReferences, name => Assert.Contains(name, new[] { Abstractions, "Tekium.Commander.Core" }));
    }

    [Fact]
    public void PluginsReferenceTheContractWithoutCopyingIt()
    {
        foreach (ProjectFile plugin in Repository.Plugins())
        {
            foreach (System.Xml.Linq.XElement item in plugin.ProjectReferenceItems)
            {
                if (ProjectFile.ReferencedName(item) != Abstractions)
                {
                    continue;
                }

                string? isPrivate = (string?)item.Attribute("Private") ?? (string?)item.Element("Private");
                Assert.True(
                    string.Equals(isPrivate, "false", StringComparison.OrdinalIgnoreCase),
                    $"{plugin.Name} must reference {Abstractions} with Private=\"false\" (invariant 6).");
            }
        }
    }
}
