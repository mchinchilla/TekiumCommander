using System.Xml.Linq;

namespace Tekium.Commander.Architecture.Tests;

/// <summary>Project and package references declared in one .csproj.</summary>
internal sealed class ProjectFile
{
    private ProjectFile(string name, string[] projectReferences, string[] packageReferences, XElement[] projectReferenceItems)
    {
        Name = name;
        ProjectReferences = projectReferences;
        PackageReferences = packageReferences;
        ProjectReferenceItems = projectReferenceItems;
    }

    public string Name { get; }

    /// <summary>Referenced project names, without directory or extension.</summary>
    public string[] ProjectReferences { get; }

    public string[] PackageReferences { get; }

    public XElement[] ProjectReferenceItems { get; }

    public static ProjectFile Load(string csprojPath)
    {
        XDocument document = XDocument.Load(csprojPath);
        XElement[] projectItems = [.. document.Descendants("ProjectReference")];
        string[] projects = [.. projectItems.Select(item => ReferencedName(item))];
        string[] packages = [.. document.Descendants("PackageReference").Select(item => (string?)item.Attribute("Include") ?? string.Empty)];
        return new ProjectFile(Path.GetFileNameWithoutExtension(csprojPath), projects, packages, projectItems);
    }

    public static string ReferencedName(XElement projectReference)
    {
        string include = (string?)projectReference.Attribute("Include") ?? string.Empty;
        return Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
    }
}
