using Tekium.Commander.Abstractions;

namespace Tekium.Commander.Operations;

/// <summary>Move an entry back to where it was.</summary>
internal readonly record struct UndoMove(VfsPath Current, VfsPath Original);
