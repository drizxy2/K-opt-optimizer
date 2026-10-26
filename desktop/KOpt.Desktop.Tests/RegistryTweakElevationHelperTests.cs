using System.Text;
using Xunit;

namespace KOpt.Desktop.Tests;

public sealed class RegistryTweakElevationHelperTests
{
    [Theory]
    [InlineData("38")]
    [InlineData("42")]
    public void AllowsOnlyTheTwoDocumentedPrioritySeparationValues(string value)
    {
        Assert.True(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", value]));
        Assert.True(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", "win32-priority-separation", value]));
    }

    [Theory]
    [InlineData("40")]
    [InlineData("4294967295")]
    [InlineData("powershell")]
    public void RejectsOtherSetValuesAndOperations(string value)
    {
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", value]));
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "shell", value]));
    }

    [Theory]
    [InlineData("network-throttling-index", "4294967295")]
    [InlineData("system-responsiveness", "0")]
    [InlineData("system-responsiveness", "10")]
    [InlineData("system-responsiveness", "20")]
    [InlineData("mmcss-games-gpu-priority", "8")]
    [InlineData("mmcss-games-priority", "6")]
    [InlineData("disable-paging-executive", "1")]
    [InlineData("power-throttling-off", "1")]
    [InlineData("ntfs-disable-last-access-update", "1")]
    [InlineData("ntfs-disable-8dot3-name-creation", "1")]
    [InlineData("mouse-data-queue-size", "200")]
    [InlineData("core-parking-visibility", "0")]
    [InlineData("delivery-optimization-download-mode", "0")]
    public void AllowsOnlyFixedMachineRegistryTargetsAndValues(string id, string value)
    {
        Assert.True(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", id, value]));
    }

    [Theory]
    [InlineData("system-responsiveness", "15")]
    [InlineData("unknown", "1")]
    [InlineData("network-throttling-index", "4294967296")]
    public void RejectsUnknownMachineTargetsAndValues(string id, string value)
    {
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", id, value]));
    }

    [Theory]
    [InlineData("""{"exists":true,"kind":4,"stringValue":null,"numericValue":2,"multiStringValue":null,"binaryBase64":null}""")]
    [InlineData("""{"exists":false,"kind":0,"stringValue":null,"numericValue":null,"multiStringValue":null,"binaryBase64":null}""")]
    public void AllowsRestoringOnlyAValidatedOriginalDwordSnapshot(string json)
    {
        Assert.True(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "restore", Encode(json)]));
        Assert.True(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "restore", "system-responsiveness", Encode(json)]));
    }

    [Theory]
    [InlineData("""{"exists":true,"kind":1,"stringValue":"other","numericValue":null,"multiStringValue":null,"binaryBase64":null}""")]
    [InlineData("""{"exists":true,"kind":4,"stringValue":null,"numericValue":4294967296,"multiStringValue":null,"binaryBase64":null}""")]
    [InlineData("""{"exists":false,"kind":0,"stringValue":null,"numericValue":2,"multiStringValue":null,"binaryBase64":null}""")]
    [InlineData("""{"exists":true,"kind":4,"stringValue":null,"numericValue":2,"multiStringValue":null,"binaryBase64":null,"path":"HKLM\\other"}""")]
    [InlineData("""{"exists":true,"kind":4,"exists":true,"stringValue":null,"numericValue":2,"multiStringValue":null,"binaryBase64":null}""")]
    public void RejectsInvalidOrExpandedRegistrySnapshots(string json)
    {
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "restore", Encode(json)]));
    }

    [Fact]
    public void RejectsMalformedInvocationArguments()
    {
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", "38", "extra"]));
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "restore", "not-base64"]));
        Assert.False(RegistryTweakElevationHelper.IsValidOperationArguments(
            ["--kopt-registry-tweak-helper", "set", "HKLM\\arbitrary", "1"]));
    }

    private static string Encode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}
