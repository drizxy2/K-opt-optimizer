using System.Buffers.Binary;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class HardwareReaderTests
{
    [Fact]
    public void ParsesEightGiBQwordRegistryValueWithoutTruncation()
    {
        var expectedBytes = 8L * 1024 * 1024 * 1024;
        var encoded = BitConverter.GetBytes((ulong)expectedBytes);

        Assert.Equal(expectedBytes, HardwareReader.ParseRegistryVram((ulong)expectedBytes));
        Assert.Equal(expectedBytes, HardwareReader.ParseRegistryVram(expectedBytes));
        Assert.Equal(expectedBytes, HardwareReader.ParseRegistryVram(encoded));
    }

    [Fact]
    public void ParsesFourByteRegistryMemoryValueAsUnsigned()
    {
        var encoded = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(encoded, 3U * 1024 * 1024 * 1024);

        Assert.Equal(3L * 1024 * 1024 * 1024, HardwareReader.ParseRegistryVram(encoded));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData("8589934592")]
    public void RejectsInvalidRegistryMemoryValues(object? value)
    {
        Assert.Null(HardwareReader.ParseRegistryVram(value));
    }

    [Fact]
    public void PrefersDeviceRegistryCapacityOverCappedWmiAdapterRam()
    {
        var resolved = HardwareReader.ResolveVramReading(
            8L * 1024 * 1024 * 1024,
            registryAmbiguous: false,
            wmiAdapterRam: uint.MaxValue);

        Assert.Equal(8L * 1024 * 1024 * 1024, resolved.Bytes);
        Assert.Equal("available", resolved.Status);
        Assert.Equal("windows_display_driver_registry", resolved.Source);
    }

    [Fact]
    public void ConflictingRegistryCapacitiesAreNotReplacedWithWmiValue()
    {
        var resolved = HardwareReader.ResolveVramReading(
            registryBytes: null,
            registryAmbiguous: true,
            wmiAdapterRam: 3U * 1024 * 1024 * 1024);

        Assert.Null(resolved.Bytes);
        Assert.Equal("ambiguous", resolved.Status);
        Assert.Equal("ambiguous_registry", resolved.Source);
    }

    [Fact]
    public void UsesWmiOnlyForValidRepresentableAdapterMemory()
    {
        var resolved = HardwareReader.ResolveVramReading(
            registryBytes: null,
            registryAmbiguous: false,
            wmiAdapterRam: 2U * 1024 * 1024 * 1024);

        Assert.Equal(2L * 1024 * 1024 * 1024, resolved.Bytes);
        Assert.Equal("available", resolved.Status);
        Assert.Equal("windows_wmi_adapter_ram", resolved.Source);
    }

    [Fact]
    public void RejectsWmiSentinelForUnrepresentableAdapterMemory()
    {
        var resolved = HardwareReader.ResolveVramReading(
            registryBytes: null,
            registryAmbiguous: false,
            wmiAdapterRam: uint.MaxValue);

        Assert.Null(resolved.Bytes);
        Assert.Equal("unavailable", resolved.Status);
        Assert.Equal("unavailable", resolved.Source);
    }
}
