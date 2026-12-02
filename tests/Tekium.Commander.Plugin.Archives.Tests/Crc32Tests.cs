using System.Text;
using Tekium.Commander.Plugin.Archives.Zip;
using Xunit;

namespace Tekium.Commander.Plugin.Archives.Tests;

/// <summary>Both CRC paths, whatever this machine has: the table one ships to every x64 machine.</summary>
public sealed class Crc32Tests
{
    /// <summary>The standard check value of CRC-32/ISO-HDLC (the zip CRC): "123456789" gives 0xCBF43926.</summary>
    [Fact]
    public void BothPathsGiveTheStandardCheckValue()
    {
        byte[] check = Encoding.ASCII.GetBytes("123456789");
        var fast = new Crc32();
        var portable = new Crc32();

        fast.Append(check);
        portable.AppendPortable(check);

        Assert.Equal(0xCBF43926u, fast.Value);
        Assert.Equal(0xCBF43926u, portable.Value);
    }

    [Fact]
    public void BothPathsAgreeOnAnyLengthAndSplit()
    {
        byte[] data = [.. Enumerable.Range(0, 1000).Select(i => (byte)(i * 131 + 17))];
        for (int length = 0; length < data.Length; length += 37)
        {
            var fast = new Crc32();
            var portable = new Crc32();
            fast.Append(data.AsSpan(0, length / 3));
            fast.Append(data.AsSpan(length / 3, length - (length / 3)));
            portable.AppendPortable(data.AsSpan(0, length));

            Assert.Equal(portable.Value, fast.Value);
        }
    }
}
