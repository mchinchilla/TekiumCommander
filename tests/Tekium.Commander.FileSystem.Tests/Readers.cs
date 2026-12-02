using Tekium.Commander.FileSystem.Reading;

namespace Tekium.Commander.FileSystem.Tests;

/// <summary>Every reader available on the current OS, so each behaviour test runs against all of them.</summary>
internal static class Readers
{
    public static Xunit.TheoryData<string> All()
    {
        var data = new Xunit.TheoryData<string> { "enumerator" };
        if (OperatingSystem.IsMacOS())
        {
            data.Add("bulk");
        }

        return data;
    }

    public static IDirectoryReader Create(string name) => name switch
    {
        "enumerator" => new EnumeratorDirectoryReader(),
        "bulk" when OperatingSystem.IsMacOS() => new BulkAttributeDirectoryReader(new EnumeratorDirectoryReader()),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
