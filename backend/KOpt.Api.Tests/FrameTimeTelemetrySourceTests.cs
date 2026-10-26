using System.Buffers.Binary;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class FrameTimeTelemetrySourceTests
{
    private const int HeaderSize = 36;
    private const int EntrySize = 5032;
    private const int FrameTimeBufferOffset = 928;
    private const int FrameTimeBufferPositionOffset = 5024;

    [Fact]
    public void RtssParserReadsRecentSamplesForMatchingPid()
    {
        var sharedMemory = CreateSnapshot(18420, now: 10_000);
        var entryOffset = HeaderSize;
        WriteUInt32(sharedMemory, entryOffset + FrameTimeBufferPositionOffset, 50);
        for (var index = 11; index <= 50; index++)
        {
            WriteUInt32(sharedMemory, entryOffset + FrameTimeBufferOffset + index * sizeof(uint), 16_700);
        }

        var result = WindowsFrameTimeTelemetrySource.RtssSharedMemoryReader.ParseSnapshot(
            sharedMemory,
            processId: 18420,
            now: 10_000);

        Assert.True(result.Available);
        Assert.Equal("rtss_shared_memory_v2", result.Source);
        Assert.Equal("available", result.Status);
        Assert.Equal(40, result.SamplesMs.Count);
        Assert.Equal(16.7, result.AverageMs);
        Assert.Equal(16.7, result.P95Ms);
    }

    [Fact]
    public void RtssParserRejectsStaleSamples()
    {
        var sharedMemory = CreateSnapshot(18420, now: 10_000);
        WriteUInt32(sharedMemory, HeaderSize + 272, 3_000);

        var result = WindowsFrameTimeTelemetrySource.RtssSharedMemoryReader.ParseSnapshot(
            sharedMemory,
            processId: 18420,
            now: 10_000);

        Assert.False(result.Available);
        Assert.Equal("none", result.Source);
        Assert.Contains("recentes", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RtssParserRejectsInvalidArrayBounds()
    {
        var sharedMemory = CreateSnapshot(18420, now: 10_000);
        WriteUInt32(sharedMemory, 16, uint.MaxValue);

        var result = WindowsFrameTimeTelemetrySource.RtssSharedMemoryReader.ParseSnapshot(
            sharedMemory,
            processId: 18420,
            now: 10_000);

        Assert.False(result.Available);
        Assert.Equal("unavailable", result.Status);
        Assert.Contains("limites", result.Limitation, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] CreateSnapshot(int processId, uint now)
    {
        var data = new byte[HeaderSize + EntrySize];
        "RTSS"u8.CopyTo(data);
        WriteUInt32(data, 4, 0x00020005);
        WriteUInt32(data, 8, EntrySize);
        WriteUInt32(data, 12, HeaderSize);
        WriteUInt32(data, 16, 1);
        WriteUInt32(data, HeaderSize, (uint)processId);
        WriteUInt32(data, HeaderSize + 272, now);
        return data;
    }

    private static void WriteUInt32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset, sizeof(uint)), value);
}
