using Tekium.Commander.Abstractions.Modules;

namespace Tekium.Commander.Plugin.Probe;

/// <summary>
/// Registers <see cref="ProbeFileSystem"/> and, like a module holding connections, runs a thread of its own until the
/// host shuts it down: a thread running plugin code keeps the plugin's context alive (docs/adr/0022). A file named
/// <c>probe-shutdown</c> next to the assembly makes the shutdown misbehave: <c>hang</c> or <c>throw</c>.
/// </summary>
public sealed class ProbeModule : ITekiumModule, IAsyncDisposable
{
    private readonly ManualResetEventSlim _stop = new();
    private Thread? _worker;

    public string Id => "tekium.probe";

    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddFileSystem(new ProbeFileSystem());
        _worker = new Thread(() => _stop.Wait()) { IsBackground = true, Name = "probe worker" };
        _worker.Start();
    }

    public async ValueTask DisposeAsync()
    {
        string marker = Path.Combine(Path.GetDirectoryName(typeof(ProbeModule).Assembly.Location) ?? string.Empty, "probe-shutdown");
        string behavior = File.Exists(marker) ? (await File.ReadAllTextAsync(marker).ConfigureAwait(false)).Trim() : string.Empty;
        if (behavior == "hang")
        {
            await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
        }

        if (behavior == "throw")
        {
            throw new InvalidOperationException("probe shutdown failed");
        }

        _stop.Set();
        _worker?.Join();
        _stop.Dispose();
    }
}
