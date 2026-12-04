using System.IO.Compression;
using System.Xml;

namespace Tekium.Commander.Plugin.Ooxml;

/// <summary>
/// An Office Open XML package (a Word document, a workbook): a zip of parts tied by relationships (ECMA-376 part 2). Part names are matched without
/// regard to case, as the format requires.
/// </summary>
internal sealed class OoxmlPackage : IDisposable
{
    /// <summary>Past this an XML part is not read: the document's text would not fit in a viewer anyway.</summary>
    internal const long MaxPartBytes = 256L * 1024 * 1024;

    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="content">The whole file. Throws <see cref="InvalidDataException"/> when it is not a zip.</param>
    public OoxmlPackage(byte[] content)
    {
        _zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in _zip.Entries)
        {
            _entries.TryAdd(entry.FullName.TrimStart('/'), entry);
        }
    }

    public bool Contains(string partName) => _entries.ContainsKey(partName);

    /// <summary>The relationships of <paramref name="partName"/> (the empty name is the package's own), by id.</summary>
    public Dictionary<string, PartRelationship> Relationships(string partName)
    {
        var relationships = new Dictionary<string, PartRelationship>(StringComparer.Ordinal);
        int slash = partName.AsSpan().LastIndexOf('/');
        string folder = slash < 0 ? string.Empty : partName[..(slash + 1)];
        string relationshipsPart = folder + "_rels/" + partName[(slash + 1)..] + ".rels";
        using XmlReader? reader = OpenXml(relationshipsPart);
        if (reader is null)
        {
            return relationships;
        }

        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship")
                {
                    continue;
                }

                string? id = OoxmlReading.Attribute(reader, "Id");
                string? type = OoxmlReading.Attribute(reader, "Type");
                string? target = OoxmlReading.Attribute(reader, "Target");
                if (id is null || type is null || target is null)
                {
                    continue;
                }

                bool external = OoxmlReading.Attribute(reader, "TargetMode") == "External";
                relationships.TryAdd(id, new PartRelationship(type, external ? target : Resolve(folder, target), external));
            }
        }

        return relationships;
    }

    /// <summary>The content type the package gives <paramref name="partName"/>, by name or by extension.</summary>
    public string? ContentType(string partName)
    {
        using XmlReader? reader = OpenXml("[Content_Types].xml");
        if (reader is null)
        {
            return null;
        }

        string extension = Path.GetExtension(partName).TrimStart('.');
        string? byExtension = null;
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (reader.LocalName == "Override"
                    && string.Equals(OoxmlReading.Attribute(reader, "PartName")?.TrimStart('/'), partName, StringComparison.OrdinalIgnoreCase))
                {
                    return OoxmlReading.Attribute(reader, "ContentType");
                }

                if (reader.LocalName == "Default"
                    && string.Equals(OoxmlReading.Attribute(reader, "Extension"), extension, StringComparison.OrdinalIgnoreCase))
                {
                    byExtension = OoxmlReading.Attribute(reader, "ContentType");
                }
            }
        }

        return byExtension;
    }

    /// <summary>A reader over an XML part; null when there is no such part or it is larger than <see cref="MaxPartBytes"/>.</summary>
    public XmlReader? OpenXml(string partName)
    {
        if (!_entries.TryGetValue(partName, out ZipArchiveEntry? entry) || entry.Length > MaxPartBytes)
        {
            return null;
        }

        return XmlReader.Create(new CappedReadStream(entry.Open(), MaxPartBytes), OoxmlReading.Settings);
    }

    /// <summary>
    /// A reader over an XML part of any declared size, and the stream under it: the caller reads what it can use and
    /// stops before <see cref="MaxPartBytes"/> by watching how far the stream has got (a sheet of millions of cells
    /// shows its first rows). Null when there is no such part.
    /// </summary>
    public XmlReader? OpenLargeXml(string partName, out CappedReadStream? stream)
    {
        stream = null;
        if (!_entries.TryGetValue(partName, out ZipArchiveEntry? entry))
        {
            return null;
        }

        stream = new CappedReadStream(entry.Open(), MaxPartBytes);
        return XmlReader.Create(stream, OoxmlReading.Settings);
    }

    /// <summary>A binary part whole (a picture); null when there is none, or it is larger than <paramref name="maxBytes"/>.</summary>
    public byte[]? ReadBytes(string partName, long maxBytes)
    {
        if (!_entries.TryGetValue(partName, out ZipArchiveEntry? entry) || entry.Length > maxBytes)
        {
            return null;
        }

        using var stream = new CappedReadStream(entry.Open(), maxBytes);
        using var content = new MemoryStream((int)entry.Length);
        stream.CopyTo(content);
        return stream.Exceeded ? null : content.ToArray();
    }

    public void Dispose() => _zip.Dispose();

    /// <summary>A relationship's target as a part name: relative to the source's folder, or to the package's root when it starts with <c>/</c>.</summary>
    internal static string Resolve(string folder, string target)
    {
        target = Uri.UnescapeDataString(target.Replace('\\', '/'));
        var segments = new List<string>();
        if (target.Length == 0 || target[0] != '/')
        {
            segments.AddRange(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        foreach (string segment in target.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }
            }
            else if (segment != ".")
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }
}
