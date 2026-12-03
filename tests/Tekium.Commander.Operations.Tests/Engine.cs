using Tekium.Commander.Abstractions;
using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.Core.Modules;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>One engine over in-memory providers, with a scripted observer.</summary>
internal sealed class Engine
{
    public Engine(params IFileSystemProvider[] providers)
    {
        Catalog.Load(new MemoryModule(providers));
    }

    public ModuleCatalog Catalog { get; } = new();

    public ScriptedObserver Observer { get; } = new();

    /// <summary>Real time throttles progress to every 100 ms; <see cref="SteppingTime"/> reports every tick.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    public Task<OperationReport> RunAsync(OperationRequest request) => CancellableAsync(request, TestContext.Current.CancellationToken);

    /// <summary>Files handled at once by a copy or move (docs/adr/0024); null takes it from the providers.</summary>
    public int? Width { get; set; }

    public Task<OperationReport> CancellableAsync(OperationRequest request, CancellationToken cancellationToken) =>
        OperationRunner.RunAsync(request, Catalog, Observer, Time, cancellationToken, Width);

    public Task<OperationReport> CopyAsync(MemoryFileSystem fs, string target, params string[] sources) =>
        RunAsync(new CopyRequest(Paths(fs, sources), fs.Path(target)));

    public Task<OperationReport> MoveAsync(MemoryFileSystem fs, string target, params string[] sources) =>
        RunAsync(new MoveRequest(Paths(fs, sources), fs.Path(target)));

    public static VfsPath[] Paths(MemoryFileSystem fs, string[] paths) => [.. paths.Select(fs.Path)];
}
