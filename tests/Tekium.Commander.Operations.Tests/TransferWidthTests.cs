using Tekium.Commander.Abstractions.FileSystem;
using Tekium.Commander.FileSystem;
using Xunit;

namespace Tekium.Commander.Operations.Tests;

/// <summary>How many files at once (docs/adr/0024 §1): parallel only when an end gains from it, within what both tolerate.</summary>
public sealed class TransferWidthTests
{
    [Fact]
    public void NoEndGainingIsOneAtATime() =>
        Assert.Equal(1, TransferWidth.Of(Declaring(16, gains: false), [Declaring(16, gains: false)]));

    [Fact]
    public void AnEndThatGainsWidensUpToWhatBothTolerate()
    {
        Assert.Equal(8, TransferWidth.Of(Declaring(8, gains: true), [Declaring(16, gains: false)]));
        Assert.Equal(8, TransferWidth.Of(Declaring(16, gains: false), [Declaring(8, gains: true)]));
        Assert.Equal(4, TransferWidth.Of(Declaring(16, gains: false), [Declaring(8, gains: true), Declaring(4, gains: false)]));
    }

    [Fact]
    public void AnEndThatToleratesOneKeepsItAtOne() =>
        Assert.Equal(1, TransferWidth.Of(Declaring(8, gains: true), [Declaring(1, gains: false)]));

    [Fact]
    public void NeverAboveTheCap() =>
        Assert.Equal(TransferWidth.Cap, TransferWidth.Of(Declaring(64, gains: true), [Declaring(64, gains: true)]));

    [Fact]
    public void AProviderThatDeclaresNothingIsOneAtATime() =>
        Assert.Equal(1, TransferWidth.Of(Declaring(8, gains: true), [new ReadOnlyProvider()]));

    /// <summary>A local copy stays serial, as before (the Copy1GB budget): local tolerates many and gains nothing.</summary>
    [Fact]
    public void LocalToLocalIsOneAtATime()
    {
        var local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        Assert.Equal(1, TransferWidth.Of(local, [local]));
        Assert.Equal(16, ((IFileSystemProvider)local).MaxConcurrentTransfers);
        Assert.False(((IFileSystemProvider)local).GainsFromConcurrentTransfers);
    }

    /// <summary>Copies to and from a server go several at once; the cap holds them.</summary>
    [Fact]
    public async Task LocalAndSftpGoSeveralAtOnce()
    {
        var local = new LocalFileSystemProvider(DirectoryReaders.ForCurrentOs());
        await using var sessions = new Tekium.Commander.Plugin.Sftp.Sessions.SftpSessions((_, _) => throw new InvalidOperationException("never connects"));
        var sftp = new Tekium.Commander.Plugin.Sftp.Files.SftpFileSystem(sessions);

        Assert.Equal(16, TransferWidth.Of(sftp, [local]));
        Assert.Equal(16, TransferWidth.Of(local, [sftp]));
    }

    /// <summary>The engine takes the width from the providers when no test forces one.</summary>
    [Fact]
    public async Task TheEngineCopiesAsWideAsTheProvidersAllow()
    {
        var fs = Declaring(8, gains: true);
        var engine = new Engine(fs) { Width = null };
        fs.AddDirectory("/src");
        fs.AddDirectory("/dst");
        string[] names = new string[20];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = "/src/f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fs.AddFile(names[i], "x");
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fs.CreateGate = gate.Task;
        Task<OperationReport> copying = engine.CopyAsync(fs, "/dst", names);
        long start = TimeProvider.System.GetTimestamp();
        while (fs.AtCreateGate < 8)
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(10), "The files never arrived at the gate.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        gate.SetResult();
        Assert.Equal(20, (await copying).Done);
        Assert.Equal(8, fs.PeakCreates);
    }

    private static MemoryFileSystem Declaring(int tolerates, bool gains) =>
        new() { MaxConcurrentTransfers = tolerates, GainsFromConcurrentTransfers = gains };
}
