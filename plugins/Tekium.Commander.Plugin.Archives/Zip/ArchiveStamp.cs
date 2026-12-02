using Tekium.Commander.Abstractions.Files;

namespace Tekium.Commander.Plugin.Archives.Zip;

/// <summary>What the archive file looked like when it was indexed. Any difference means it changed: read it again.</summary>
internal readonly record struct ArchiveStamp(long Size, long LastWriteUtcTicks, EntryIdentity? Identity);
