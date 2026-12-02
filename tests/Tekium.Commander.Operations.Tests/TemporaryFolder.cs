namespace Tekium.Commander.Operations.Tests;

/// <summary>A fresh folder under the OS temp path, removed with everything in it. Links inside are removed, not followed.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    public TemporaryFolder()
    {
        Root = Path.Join(Path.GetTempPath(), "tekium-ops-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(string relative) => Path.Join(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}
