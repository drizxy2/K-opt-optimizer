using KOpt.Api.Models;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public class PreferencesValidatorTests
{
    [Theory]
    [InlineData("valorant.exe", "valorant.exe")]
    [InlineData("  Cyberpunk2077.EXE  ", "cyberpunk2077.exe")]
    [InlineData("a.exe", "a.exe")]
    [InlineData("my_game-v2.1.exe", "my_game-v2.1.exe")]
    public void TryNormalizeExecutableName_AcceptsValidNames(string input, string expected)
    {
        var isValid = PreferencesValidator.TryNormalizeExecutableName(input, out var normalized, out var reason);

        Assert.True(isValid);
        Assert.Equal(expected, normalized);
        Assert.Equal(string.Empty, reason);
    }

    [Theory]
    [InlineData(null, "empty")]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("game", "invalid_format")]
    [InlineData("..\\game.exe", "path_traversal")]
    [InlineData("C:\\Games\\game.exe", "path_not_allowed")]
    [InlineData("/usr/bin/game.exe", "path_not_allowed")]
    [InlineData("*.exe", "invalid_format")]
    [InlineData(".exe", "invalid_format")]
    [InlineData("game exe", "invalid_format")]
    public void TryNormalizeExecutableName_RejectsInvalidNames(string? input, string expectedReason)
    {
        var isValid = PreferencesValidator.TryNormalizeExecutableName(input, out var normalized, out var reason);

        Assert.False(isValid);
        Assert.Equal(string.Empty, normalized);
        Assert.Equal(expectedReason, reason);
    }

    [Fact]
    public void TryNormalizeExecutableName_RejectsNamesAboveTheLengthLimit()
    {
        var tooLong = $"{new string('a', PreferencesValidator.MaxExecutableNameLength)}.exe";

        Assert.False(PreferencesValidator.TryNormalizeExecutableName(tooLong, out _, out var reason));
        Assert.Equal("too_long", reason);
    }

    [Fact]
    public void NormalizeExecutableList_TrimsLowercasesAndRemovesDuplicates()
    {
        var normalized = PreferencesValidator.NormalizeExecutableList(
            new[] { "  Obs.EXE ", "obs.exe", "cs2.exe" },
            "games");

        Assert.Equal(new[] { "obs.exe", "cs2.exe" }, normalized);
    }

    [Fact]
    public void NormalizeExecutableList_AcceptsCatalogsLargerThanOneHundredEntries()
    {
        var entries = Enumerable.Range(0, 1_000)
            .Select(index => $"game{index}.exe")
            .ToArray();

        var normalized = PreferencesValidator.NormalizeExecutableList(entries, "games");

        Assert.Equal(1_000, normalized.Count);
    }

    [Fact]
    public void TryNormalizeExecutableName_AcceptsTheWindowsFilenameLengthLimit()
    {
        var executable = $"{new string('a', PreferencesValidator.MaxExecutableNameLength - ".exe".Length)}.exe";

        Assert.True(PreferencesValidator.TryNormalizeExecutableName(executable, out var normalized, out _));
        Assert.Equal(executable, normalized);
    }

    [Fact]
    public void NormalizeExecutableList_RejectsInvalidEntry()
    {
        var exception = Assert.Throws<ApiException>(
            () => PreferencesValidator.NormalizeExecutableList(new[] { "obs.exe", "..\\evil.exe" }, "games"));

        Assert.Equal(400, (int)exception.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, exception.Code);
        Assert.Contains("evil.exe", exception.Message);
    }

    [Fact]
    public void NormalizeExecutableList_RejectsMoreEntriesThanTheLimit()
    {
        var entries = Enumerable.Range(0, PreferencesValidator.MaxListEntries + 1)
            .Select(index => $"game{index}.exe")
            .ToArray();

        var exception = Assert.Throws<ApiException>(
            () => PreferencesValidator.NormalizeExecutableList(entries, "games"));

        Assert.Equal(ErrorCodes.ValidationError, exception.Code);
        Assert.Contains("limite", exception.Message);
    }

    [Fact]
    public void NormalizeChoice_AcceptsValueFromAllowListAndRejectsOthers()
    {
        var normalized = PreferencesValidator.NormalizeChoice(
            "PHYSICAL",
            PreferencesValidator.AllowedAffinityProfiles,
            "affinityProfile");
        Assert.Equal("physical", normalized);

        var exception = Assert.Throws<ApiException>(() => PreferencesValidator.NormalizeChoice(
            "performance",
            PreferencesValidator.AllowedAffinityProfiles,
            "affinityProfile"));
        Assert.Equal(ErrorCodes.ValidationError, exception.Code);
        Assert.Contains("all, physical, smt", exception.Message);
    }

    [Fact]
    public void NormalizeTweaks_RejectsUnknownIdsAndMergesKnownOnes()
    {
        var exception = Assert.Throws<ApiException>(() => PreferencesValidator.NormalizeTweaks(
            new Dictionary<string, bool> { ["hags"] = true, ["unknown-tweak"] = true },
            "tweaks"));
        Assert.Equal(ErrorCodes.ValidationError, exception.Code);
        Assert.Contains("unknown-tweak", exception.Message);

        var merged = PreferencesValidator.NormalizeTweaks(
            new Dictionary<string, bool> { ["hags"] = true },
            "tweaks");

        Assert.True(merged["hags"]);
        Assert.Equal(TweakCatalog.KnownIds.Count, merged.Count);
        Assert.False(merged["windows-game-mode"]);
    }

    [Fact]
    public void NormalizeTweaks_MigratesLegacyServiceIdAndKeepsGenericRegistryDisabled()
    {
        var normalized = PreferencesValidator.NormalizeTweaks(
            new Dictionary<string, bool>
            {
                ["disable-background-services"] = true,
                ["advanced-registry-tuning"] = true
            },
            "tweaks");

        Assert.True(normalized["telemetry-service-pause"]);
        Assert.False(normalized.ContainsKey("disable-background-services"));
        Assert.False(normalized["advanced-registry-tuning"]);
    }

    [Fact]
    public void NormalizeTweaks_CanonicalTelemetryIdWinsOverLegacyAlias()
    {
        var normalized = PreferencesValidator.NormalizeTweaks(
            new Dictionary<string, bool>
            {
                ["disable-background-services"] = true,
                ["telemetry-service-pause"] = false
            },
            "tweaks");

        Assert.False(normalized["telemetry-service-pause"]);
    }

    [Fact]
    public void Sanitize_DropsInvalidValuesAndReportsChange()
    {
        var dirty = new PreferencesDocument(
            SchemaVersion: 1,
            Whitelist: new[] { "Obs.exe", "obs.exe", "../evil.exe" },
            Games: null,
            MonitorEnabled: true,
            AffinityProfile: "performance",
            GamePriority: "turbo",
            Tweaks: new Dictionary<string, bool> { ["hags"] = true, ["nope"] = true },
            UpdatedAt: null);

        var (document, changed) = PreferencesValidator.Sanitize(dirty);

        Assert.True(changed);
        Assert.Equal(new[] { "obs.exe" }, document.Whitelist);
        Assert.Empty(document.Games!);
        Assert.True(document.MonitorEnabled);
        Assert.Equal("all", document.AffinityProfile);
        Assert.Equal("normal", document.GamePriority);
        Assert.True(document.Tweaks!["hags"]);
        Assert.False(document.Tweaks!.ContainsKey("nope"));
    }
}
