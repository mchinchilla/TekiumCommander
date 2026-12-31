using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Tekium.Commander.Testing;
using Xunit;

namespace Tekium.Commander.Plugins.Tests;

/// <summary>The wait the unloading tests share: patient with a late release, and never blind to a leak.</summary>
public sealed class UnloadedContextTests
{
    [Fact]
    public void AContextLetGoOfLateIsStillSeenCollected()
    {
        // Far longer than twenty collections in a row take.
        (WeakReference context, Thread holder) = Unload(heldFor: TimeSpan.FromMilliseconds(500));

        UnloadedContext.WaitCollected(context);

        Assert.False(context.IsAlive);
        holder.Join();
    }

    [Fact]
    public void AContextStillReferencedIsAliveAtTheDeadline()
    {
        (WeakReference context, Thread holder) = Unload(heldFor: TimeSpan.FromSeconds(2));

        UnloadedContext.WaitCollected(context, deadline: TimeSpan.FromMilliseconds(200));

        Assert.True(context.IsAlive);
        holder.Join();
    }

    /// <summary>Out of line: no local of the test may root the context.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, Thread Holder) Unload(TimeSpan heldFor)
    {
        var context = new AssemblyLoadContext("late", isCollectible: true);
        var reference = new WeakReference(context);
        var holder = new Thread(held =>
        {
            Thread.Sleep(heldFor);
            GC.KeepAlive(held);
        });
        holder.Start(context);
        context.Unload();
        return (reference, holder);
    }
}
