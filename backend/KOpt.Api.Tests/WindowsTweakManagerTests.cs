using System.Text.Json;
using System.Runtime.Versioning;
using KOpt.Api.Models;
using KOpt.Api.Services;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class WindowsTweakManagerTests
{
    [Theory]
    [InlineData(null, "inferred_disabled")]
    [InlineData(1, "disabled")]
    [InlineData(2, "enabled")]
    [InlineData(0, "unknown")]
    [InlineData(3, "unknown")]
    [InlineData("2", "unknown")]
    public void HagsRegistryValueMapsOnlyKnownDwordModes(object? value, string expectedState)
    {
        Assert.Equal(expectedState, WindowsTweakAdapter.MapHagsRegistryValue(value));
    }

    [Theory]
    [InlineData(false, null, "system_default")]
    [InlineData(true, 0L, "disabled")]
    [InlineData(true, 1L, "enabled")]
    [InlineData(true, 2L, "unknown")]
    public void GameModeRegistryValueMapsOnlyKnownDwordModes(
        bool exists,
        long? value,
        string expectedState)
    {
        Assert.Equal(
            expectedState,
            WindowsTweakAdapter.MapGameModeRegistryValue(
                exists,
                4,
                value));
    }

    [Fact]
    public void GameModeRegistryValueRejectsUnsupportedRegistryKinds()
    {
        Assert.Equal(
            "unknown",
            WindowsTweakAdapter.MapGameModeRegistryValue(
                true,
                1,
                1));
    }

    [Theory]
    [InlineData(false, 0, null, "system_default")]
    [InlineData(true, 4, 2L, "enabled")]
    [InlineData(true, 4, 0L, "disabled")]
    [InlineData(true, 4, 1L, "disabled")]
    [InlineData(true, 4, 3L, "disabled")]
    [InlineData(true, 1, 2L, "unknown")]
    [InlineData(true, 4, 4L, "unknown")]
    public void VisualEffectsRegistryValueMapsOnlyKnownDwordModes(
        bool exists,
        int kind,
        long? value,
        string expectedState)
    {
        Assert.Equal(
            expectedState,
            WindowsTweakAdapter.MapVisualEffectsState(exists, kind, value));
    }

    [Fact]
    public void PerGameGpuPreferenceChangesOnlyItsOwnEntry()
    {
        const string original = "VendorOption=Keep;GpuPreference=1;OtherOption=Preserve;";

        var enabled = WindowsTweakAdapter.UpdateGameExecutablePreference(
            "high-performance-gpu", original, enabled: true);
        var disabled = WindowsTweakAdapter.UpdateGameExecutablePreference(
            "high-performance-gpu", enabled, enabled: false);

        Assert.Equal("VendorOption=Keep;OtherOption=Preserve;GpuPreference=2;", enabled);
        Assert.Equal("VendorOption=Keep;OtherOption=Preserve;", disabled);
    }

    [Fact]
    public void PerGameFullscreenPreferencePreservesOtherCompatibilityFlags()
    {
        const string original = "~ RUNASADMIN HIGHDPIAWARE";

        var enabled = WindowsTweakAdapter.UpdateGameExecutablePreference(
            "disable-fullscreen-optimizations", original, enabled: true);
        var disabled = WindowsTweakAdapter.UpdateGameExecutablePreference(
            "disable-fullscreen-optimizations", enabled, enabled: false);

        Assert.Equal("~ RUNASADMIN HIGHDPIAWARE DISABLEDXMAXIMIZEDWINDOWEDMODE", enabled);
        Assert.Equal(original, disabled);
    }

    [Theory]
    [InlineData(null, "disabled")]
    [InlineData("GpuPreference=0;", "disabled")]
    [InlineData("GpuPreference=1;", "disabled")]
    [InlineData("GpuPreference=2;", "enabled")]
    [InlineData("GpuPreference=unsupported;", "unknown")]
    public void PerGameGpuPreferenceStateRequiresKnownValue(string? value, string expectedState)
    {
        var snapshot = value is null
            ? new RegistryValueSnapshot(false, 0)
            : new RegistryValueSnapshot(true, 1, StringValue: value);

        Assert.Equal(
            expectedState,
            WindowsTweakAdapter.MapGameExecutableTweakState("high-performance-gpu", snapshot));
    }

    [Theory]
    [InlineData("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "enabled")]
    [InlineData("00000000-0000-0000-0000-000000000001", "disabled")]
    public void PowerPlanStateMapsTheActiveWindowsPlan(string activeScheme, string expectedState)
    {
        Assert.Equal(expectedState, WindowsTweakAdapter.MapPowerPlanState(Guid.Parse(activeScheme)));
    }

    [Fact]
    public void PowerPlanStateReportsReadFailureAsUnavailable()
    {
        Assert.Equal("unavailable", WindowsTweakAdapter.MapPowerPlanState(null));
    }

    [Theory]
    [InlineData("advanced-registry-tuning", "pending_validation")]
    [InlineData("unknown-id", "unknown")]
    public void UnavailableTweaksDoNotClaimAnObservedWindowsState(string id, string expectedState)
    {
        Assert.Equal(expectedState, WindowsTweakAdapter.MapUnavailableTweakState(id));
    }

    [Fact]
    public void AdvancedRegistryCatalogRemainsBlockedUntilEachSettingIsValidated()
    {
        var adapter = new WindowsTweakAdapter();

        Assert.False(adapter.IsAvailable("advanced-registry-tuning", out var limitation));
        Assert.Equal("pending_validation", WindowsTweakAdapter.MapUnavailableTweakState("advanced-registry-tuning"));
        Assert.Contains("revisão individual", limitation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("restauração", limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("tcp-ack-frequency", "interface de rede")]
    [InlineData("tcp-nodelay", "interface de rede")]
    [InlineData("shutdown-wait-to-kill-service-timeout", "serviços")]
    [InlineData("shutdown-wait-to-kill-app-timeout", "encerramento")]
    [InlineData("shutdown-hung-app-timeout", "trabalho não salvo")]
    [InlineData("shutdown-auto-end-tasks", "trabalho não salvo")]
    [InlineData("game-dvr-fse-behavior-mode", "global")]
    [InlineData("game-dvr-dxgi-honor-fullscreen-compatible", "global")]
    [InlineData("mouse-acceleration", "perfil do usuário")]
    public void AdvancedRegistryItemsWithUnacceptableScopeOrRiskRemainExplicitlyBlocked(
        string id,
        string reason)
    {
        var adapter = new WindowsTweakAdapter();

        Assert.False(adapter.IsAvailable(id, out var limitation));
        Assert.Contains(reason, limitation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("unavailable", WindowsTweakAdapter.MapUnavailableTweakState(id));
    }

    [Theory]
    [InlineData("tcp-ack-frequency")]
    [InlineData("tcp-nodelay")]
    [InlineData("shutdown-wait-to-kill-service-timeout")]
    [InlineData("shutdown-wait-to-kill-app-timeout")]
    [InlineData("shutdown-hung-app-timeout")]
    [InlineData("shutdown-auto-end-tasks")]
    [InlineData("game-dvr-fse-behavior-mode")]
    [InlineData("game-dvr-dxgi-honor-fullscreen-compatible")]
    [InlineData("mouse-acceleration")]
    public void BlockedAdvancedRegistryItemsCannotBeAppliedOrPersisted(string id)
    {
        var journal = new InMemoryTweakJournal();
        var manager = new WindowsTweakManager(new WindowsTweakAdapter(), journal);

        var result = manager.Apply(
            id,
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.False(result.Success);
        Assert.False(result.Enabled);
        Assert.Contains("Bloqueado", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(journal.Read());
    }

    [Theory]
    [InlineData(0x26)]
    [InlineData(0x2A)]
    public void Win32PrioritySeparationUsesTheSelectedAllowlistedValueAndPersistsBackup(int value)
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2);
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, value));

        Assert.True(result.Success);
        Assert.Equal(value, adapter.CurrentValue);
        Assert.True(adapter.BackupExistedWhenSet);
        var saved = Assert.Single(journal.Read()).Value;
        Assert.Equal(2L, JsonSerializer.Deserialize<RegistryValueSnapshot>(saved.SnapshotJson)!.NumericValue);
        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "win32-priority-separation");
        Assert.True(status.RebootRequired);
        Assert.True(status.RequiresAdministrator);
        Assert.Equal(value, status.ConfiguredValue);
    }

    [Fact]
    public void Win32PrioritySeparationRejectsValuesOutsideTheExplicitOptions()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2);
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x28)));

        Assert.Equal("VALIDATION_ERROR", error.Code);
        Assert.Equal(2L, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void Win32PrioritySeparationRestoresTheOriginalValueFromThePersistedBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2);
        var manager = new WindowsTweakManager(adapter, journal);
        manager.Apply("win32-priority-separation", new ApplyWindowsTweakRequest(true, true, true, 0x26));

        var result = manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(false, true, true));

        Assert.True(result.Success);
        Assert.Equal(2L, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void Win32PrioritySeparationCapturesAnExistingValueBeforeAnyFutureChange()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 0x26);
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(false, true, true));

        Assert.True(result.Success);
        Assert.Equal(0x26L, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void MachineRegistryTweakPersistsOriginalValueBeforeApplyingAndRestoresIt()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal);

        var applied = manager.Apply(id, new ApplyWindowsTweakRequest(true, true, true, 10));

        Assert.True(applied.Success);
        Assert.Equal(10, adapter.CurrentValue);
        Assert.True(adapter.BackupExistedWhenSet);
        Assert.Equal(20, JsonSerializer.Deserialize<RegistryValueSnapshot>(
            Assert.Single(journal.Read()).Value.SnapshotJson)!.NumericValue);

        var status = manager.GetStatus().Tweaks.Single(item => item.Id == id);
        Assert.True(status.RequiresAdministrator);
        Assert.True(status.RebootRequired);
        Assert.Equal(10, status.ConfiguredValue);

        var restored = manager.Apply(id, new ApplyWindowsTweakRequest(false, true, true));
        Assert.True(restored.Success);
        Assert.Equal(20, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void PermanentOriginalSnapshotSurvivesTweakDeactivation()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var snapshots = new InMemoryOriginalSnapshotStore();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal, snapshots);

        Assert.True(manager.Apply(id, new ApplyWindowsTweakRequest(true, true, true, 10)).Success);
        var original = Assert.Single(snapshots.Read()).Value;
        Assert.Equal(20L, JsonSerializer.Deserialize<RegistryValueSnapshot>(original.SnapshotJson)!.NumericValue);

        Assert.True(manager.Apply(id, new ApplyWindowsTweakRequest(false, true, true)).Success);

        Assert.Empty(journal.Read());
        Assert.Equal(original, Assert.Single(snapshots.Read()).Value);
    }

    [Fact]
    public void InitialSnapshotIsCapturedBeforeMutationAndUsedWhenDeactivating()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var snapshots = new InMemoryOriginalSnapshotStore();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal, snapshots);

        manager.InitializeOriginalSnapshots();

        var original = Assert.Single(snapshots.Read()).Value;
        Assert.Equal(20L, JsonSerializer.Deserialize<RegistryValueSnapshot>(original.SnapshotJson)!.NumericValue);

        Assert.True(manager.Apply(id, new ApplyWindowsTweakRequest(true, true, true, 10)).Success);
        Assert.Equal(10, adapter.CurrentValue);

        Assert.True(manager.Apply(id, new ApplyWindowsTweakRequest(false, true, true)).Success);

        Assert.Equal(20, adapter.CurrentValue);
        Assert.Empty(journal.Read());
        Assert.Equal(original, Assert.Single(snapshots.Read()).Value);
    }

    [Fact]
    public void FailedInitialSnapshotPreventsTweakFromBeingEnabled()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal, new FailingOriginalSnapshotStore());

        Assert.Throws<IOException>(manager.InitializeOriginalSnapshots);
        Assert.Equal(20L, adapter.CurrentValue);
        Assert.False(adapter.BackupExistedWhenSet);
    }

    [Fact]
    public void PermanentSnapshotFailurePreventsRegistryMutation()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal, new FailingOriginalSnapshotStore());

        Assert.Throws<IOException>(() => manager.Apply(
            id,
            new ApplyWindowsTweakRequest(true, true, true, 10)));

        Assert.Equal(20L, adapter.CurrentValue);
        Assert.False(adapter.BackupExistedWhenSet);
    }

    [Fact]
    public void MachineRegistryTweakPreservesUnsignedDwordValues()
    {
        const string id = "network-throttling-index";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 10);
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            id,
            new ApplyWindowsTweakRequest(true, true, true, uint.MaxValue));

        Assert.True(result.Success);
        Assert.Equal((long)uint.MaxValue, adapter.CurrentValue);
        Assert.Equal((long)uint.MaxValue, manager.GetStatus().Tweaks.Single(item => item.Id == id).ConfiguredValue);
    }

    [Fact]
    public void MachineRegistryTweakRejectsUnallowlistedValuesWithoutCreatingBackup()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20);
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            id,
            new ApplyWindowsTweakRequest(true, true, true, 15)));

        Assert.Equal("VALIDATION_ERROR", error.Code);
        Assert.Equal(20, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void MachineRegistryTweakWriteFailureRestoresOriginalAndRemovesBackup()
    {
        const string id = "system-responsiveness";
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingMachineRegistryTweakAdapter(journal, id, initialValue: 20)
        {
            SetFailure = new IOException("write failed")
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            id,
            new ApplyWindowsTweakRequest(true, true, true, 10)));

        Assert.Equal("TWEAK_OPERATION_FAILED", error.Code);
        Assert.Equal(20, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void Win32PrioritySeparationCancellationDoesNotKeepAnUnusedBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2)
        {
            SetFailure = new OperationCanceledException("UAC cancelado.")
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x26));

        Assert.False(result.Success);
        Assert.Equal(2L, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void Win32PrioritySeparationWriteFailureRestoresOriginalAndRemovesBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2)
        {
            SetFailure = new IOException("write failed")
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x26)));

        Assert.Equal("TWEAK_OPERATION_FAILED", error.Code);
        Assert.Equal(2L, adapter.CurrentValue);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void Win32PrioritySeparationKeepsBackupWhenWriteAndRollbackFail()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2)
        {
            SetFailure = new IOException("write failed"),
            RestoreFailure = new IOException("restore failed")
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x26)));

        Assert.Equal("TWEAK_OPERATION_FAILED", error.Code);
        Assert.Equal(false, error.Details!.GetType().GetProperty("rollbackCompleted")?.GetValue(error.Details));
        Assert.Equal(2L, adapter.CurrentValue);
        Assert.Contains("win32-priority-separation", journal.Read().Keys);
    }

    [Fact]
    public void Win32PrioritySeparationCancellationDuringRestoreKeepsTheBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2)
        {
            RestoreFailure = new OperationCanceledException("UAC cancelado.")
        };
        var manager = new WindowsTweakManager(adapter, journal);
        Assert.True(manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x26)).Success);

        var result = manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(false, true, true));

        Assert.False(result.Success);
        Assert.Equal(0x26L, adapter.CurrentValue);
        Assert.Contains("win32-priority-separation", journal.Read().Keys);
    }

    [Fact]
    public void Win32PrioritySeparationRecoveryCancellationKeepsBackupAndBlocksStartupRecovery()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingPrioritySeparationAdapter(journal, initialValue: 2)
        {
            RestoreFailure = new OperationCanceledException("UAC cancelado.")
        };
        var manager = new WindowsTweakManager(adapter, journal);
        Assert.True(manager.Apply(
            "win32-priority-separation",
            new ApplyWindowsTweakRequest(true, true, true, 0x26)).Success);

        var error = Assert.Throws<InvalidOperationException>(manager.RestoreExperimentalTweaks);

        Assert.Contains("win32-priority-separation", journal.Read().Keys);
        Assert.IsType<AggregateException>(error.InnerException);
    }

    [Theory]
    [InlineData("mmcss-priority-boost", "MMCSS")]
    [InlineData("directstorage-bypass-io", "DirectStorage")]
    [InlineData("hibernate-file-disable", "hibernação")]
    [InlineData("paged-pool-quota-boost", "pool paginado")]
    public void AdditionalExperimentalTweaksRemainBlockedWithSpecificReasons(string id, string reason)
    {
        var adapter = new WindowsTweakAdapter();

        Assert.True(TweakCatalog.IsKnown(id));
        Assert.False(adapter.IsAvailable(id, out var limitation));
        Assert.False(string.IsNullOrWhiteSpace(limitation));
        if (OperatingSystem.IsWindows())
            Assert.Contains(reason, limitation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StatusReportsObservedWindowsStateSeparatelyFromKoptBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal) { ObservedState = "enabled" };
        var manager = new WindowsTweakManager(adapter, journal);

        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");

        Assert.True(status.Enabled);
        Assert.Equal("enabled", status.ObservedState);
    }

    [Fact]
    public void HagsStatusReflectsWindowsStateAndReportsBackupSeparately()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingHagsAdapter(journal, new RegistryValueSnapshot(true, 4, NumericValue: 2));
        var manager = new WindowsTweakManager(adapter, journal);

        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "hags");

        Assert.True(status.Enabled);
        Assert.Equal("enabled", status.ObservedState);
        Assert.False(status.RollbackBackupAvailable);
    }

    [Fact]
    public void HagsRestoresTheStateCapturedBeforeItWasEnabled()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingHagsAdapter(journal, new RegistryValueSnapshot(true, 4, NumericValue: 1));
        var manager = new WindowsTweakManager(adapter, journal);

        var enabled = manager.Apply("hags", new ApplyWindowsTweakRequest(true, true, true));
        var enabledStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "hags");

        Assert.True(enabled.Success);
        Assert.True(enabled.Enabled);
        Assert.Equal("enabled", enabledStatus.ObservedState);
        Assert.True(enabledStatus.RollbackBackupAvailable);

        var restored = manager.Apply("hags", new ApplyWindowsTweakRequest(false, true, true));
        var restoredStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "hags");

        Assert.True(restored.Success);
        Assert.False(restored.Enabled);
        Assert.Equal("disabled", restoredStatus.ObservedState);
        Assert.False(restoredStatus.RollbackBackupAvailable);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void GameModeRestoresTheStateCapturedBeforeItWasEnabled()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingGameModeAdapter(journal, new RegistryValueSnapshot(true, 4, NumericValue: 0));
        var manager = new WindowsTweakManager(adapter, journal);

        var initialStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");
        Assert.False(initialStatus.Enabled);
        Assert.False(initialStatus.RollbackBackupAvailable);

        var enabled = manager.Apply("windows-game-mode", new ApplyWindowsTweakRequest(true, true, true));
        var enabledStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");

        Assert.True(enabled.Success);
        Assert.True(enabled.Enabled);
        Assert.Equal("enabled", enabledStatus.ObservedState);
        Assert.True(enabledStatus.RollbackBackupAvailable);

        var restored = manager.Apply("windows-game-mode", new ApplyWindowsTweakRequest(false, true, true));
        var restoredStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");

        Assert.True(restored.Success);
        Assert.False(restored.Enabled);
        Assert.Equal("disabled", restoredStatus.ObservedState);
        Assert.False(restoredStatus.RollbackBackupAvailable);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void GameModeRestoresAnOriginallyMissingValueAcrossRepeatedToggles()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingGameModeAdapter(journal, new RegistryValueSnapshot(false, 0));
        var manager = new WindowsTweakManager(adapter, journal);

        for (var cycle = 0; cycle < 2; cycle++)
        {
            Assert.True(manager.Apply("windows-game-mode", new ApplyWindowsTweakRequest(true, true, true)).Success);
            Assert.Equal("enabled", manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode").ObservedState);

            Assert.True(manager.Apply("windows-game-mode", new ApplyWindowsTweakRequest(false, true, true)).Success);
            var status = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");
            Assert.Equal("system_default", status.ObservedState);
            Assert.False(status.RollbackBackupAvailable);
            Assert.Empty(journal.Read());
        }
    }

    [Fact]
    public void GameDvrCanBeDisabledAndRestoresOriginalValues()
    {
        var journal = new InMemoryTweakJournal();
        var original = new GameDvrSnapshot(
            new RegistryValueSnapshot(true, 4, NumericValue: 1),
            new RegistryValueSnapshot(true, 4, NumericValue: 1));
        var adapter = new RecordingExperimentalRegistryAdapter(original, null);
        var manager = new WindowsTweakManager(adapter, journal);

        var enabled = manager.Apply("game-bar-dvr-disable", new ApplyWindowsTweakRequest(true, true, true));
        Assert.True(enabled.Success);
        Assert.Equal("enabled", manager.GetStatus().Tweaks.Single(item => item.Id == "game-bar-dvr-disable").ObservedState);
        Assert.True(journal.Read().ContainsKey("game-bar-dvr-disable"));

        var restored = manager.Apply("game-bar-dvr-disable", new ApplyWindowsTweakRequest(false, true, true));
        Assert.True(restored.Success);
        Assert.Equal(original, adapter.GameDvr);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void BackgroundAppsCanBeDisabledAndRestoresOriginalValue()
    {
        var journal = new InMemoryTweakJournal();
        var original = new RegistryValueSnapshot(true, 4, NumericValue: 0);
        var adapter = new RecordingExperimentalRegistryAdapter(null, original);
        var manager = new WindowsTweakManager(adapter, journal);

        var enabled = manager.Apply("disable-background-apps-hkcu", new ApplyWindowsTweakRequest(true, true, true));
        Assert.True(enabled.Success);
        Assert.Equal("enabled", manager.GetStatus().Tweaks.Single(item => item.Id == "disable-background-apps-hkcu").ObservedState);
        Assert.True(journal.Read().ContainsKey("disable-background-apps-hkcu"));

        var restored = manager.Apply("disable-background-apps-hkcu", new ApplyWindowsTweakRequest(false, true, true));
        Assert.True(restored.Success);
        Assert.Equal(original, adapter.BackgroundApps);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void VisualEffectsProfileCanBeEnabledAndRestoresOriginalValue()
    {
        var journal = new InMemoryTweakJournal();
        var original = new RegistryValueSnapshot(true, 4, NumericValue: 1);
        var adapter = new RecordingExperimentalRegistryAdapter(null, null, original);
        var manager = new WindowsTweakManager(adapter, journal);

        var enabled = manager.Apply("visual-effects-performance", new ApplyWindowsTweakRequest(true, true, true));
        Assert.True(enabled.Success);
        Assert.Equal("enabled", manager.GetStatus().Tweaks.Single(item => item.Id == "visual-effects-performance").ObservedState);
        Assert.True(journal.Read().ContainsKey("visual-effects-performance"));

        var restored = manager.Apply("visual-effects-performance", new ApplyWindowsTweakRequest(false, true, true));
        Assert.True(restored.Success);
        Assert.Equal(original, adapter.VisualEffects);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void VisualEffectsProfileRecoveryRestoresOriginalValue()
    {
        var journal = new InMemoryTweakJournal();
        var original = new RegistryValueSnapshot(true, 4, NumericValue: 1);
        var adapter = new RecordingExperimentalRegistryAdapter(null, null, original);
        var manager = new WindowsTweakManager(adapter, journal);
        Assert.True(manager.Apply(
            "visual-effects-performance",
            new ApplyWindowsTweakRequest(true, true, true)).Success);

        manager.RestoreExperimentalTweaks();

        Assert.Equal(original, adapter.VisualEffects);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void ExperimentalTweakRecoveryRestoresSavedStateAndRemovesJournalEntry()
    {
        var journal = new InMemoryTweakJournal();
        var original = new RegistryValueSnapshot(true, 4, NumericValue: 0);
        var adapter = new RecordingExperimentalRegistryAdapter(null, original);
        var manager = new WindowsTweakManager(adapter, journal);
        Assert.True(manager.Apply(
            "disable-background-apps-hkcu",
            new ApplyWindowsTweakRequest(true, true, true)).Success);

        manager.RestoreExperimentalTweaks();

        Assert.Equal(original, adapter.BackgroundApps);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void ExperimentalTweakRecoveryKeepsJournalWhenRestorationFails()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingExperimentalRegistryAdapter(
            null,
            new RegistryValueSnapshot(true, 4, NumericValue: 0))
        {
            RestoreFailure = new IOException("restore failed")
        };
        var manager = new WindowsTweakManager(adapter, journal);
        Assert.True(manager.Apply(
            "disable-background-apps-hkcu",
            new ApplyWindowsTweakRequest(true, true, true)).Success);

        Assert.Throws<InvalidOperationException>(manager.RestoreExperimentalTweaks);

        Assert.Contains("disable-background-apps-hkcu", journal.Read().Keys);
    }

    [Fact]
    public void DiagTrackCanBePausedAndRestoredWithItsOriginalServiceState()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingDiagTrackAdapter(journal, new DiagTrackServiceSnapshot(2, true));
        var manager = new WindowsTweakManager(adapter, journal);

        var paused = manager.Apply("telemetry-service-pause", new ApplyWindowsTweakRequest(true, true, true));
        var pausedStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "telemetry-service-pause");

        Assert.True(paused.Success);
        Assert.True(paused.Enabled);
        Assert.Equal("enabled", pausedStatus.ObservedState);
        Assert.True(pausedStatus.RollbackBackupAvailable);
        Assert.True(adapter.BackupExistedWhenPaused);

        var restored = manager.Apply("telemetry-service-pause", new ApplyWindowsTweakRequest(false, true, true));
        var restoredStatus = manager.GetStatus().Tweaks.Single(item => item.Id == "telemetry-service-pause");

        Assert.True(restored.Success);
        Assert.False(restored.Enabled);
        Assert.Equal("disabled", restoredStatus.ObservedState);
        Assert.False(restoredStatus.RollbackBackupAvailable);
        Assert.Equal(new DiagTrackServiceSnapshot(2, true), adapter.CurrentSnapshot);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void DiagTrackAlreadyPausedOutsideKoptIsObservedWithoutInventingARollbackBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingDiagTrackAdapter(journal, new DiagTrackServiceSnapshot(4, false));
        var manager = new WindowsTweakManager(adapter, journal);

        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "telemetry-service-pause");

        Assert.True(status.Enabled);
        Assert.Equal("enabled", status.ObservedState);
        Assert.False(status.RollbackBackupAvailable);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void DiagTrackPolicyBlockedElevationDoesNotTryAnAlternateOperation()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingDiagTrackAdapter(journal, new DiagTrackServiceSnapshot(2, true))
        {
            EnableFailure = new WindowsPolicyBlockedException(
                "O Windows bloqueou a inicialização do helper (código 1260).",
                new System.ComponentModel.Win32Exception(1260))
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply("telemetry-service-pause", new ApplyWindowsTweakRequest(true, true, true));

        Assert.False(result.Success);
        Assert.Equal("disabled", adapter.GetObservedState("telemetry-service-pause"));
        Assert.Equal(1, adapter.EnableWithSnapshotCount);
        Assert.Equal(0, adapter.RestoreCount);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void HagsOffAfterEnableRestoresAnOriginallyAbsentDefaultValue()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingHagsAdapter(journal, new RegistryValueSnapshot(false, 0));
        var manager = new WindowsTweakManager(adapter, journal);

        Assert.Equal("inferred_disabled", manager.GetStatus().Tweaks.Single(item => item.Id == "hags").ObservedState);
        Assert.True(manager.Apply("hags", new ApplyWindowsTweakRequest(true, true, true)).Success);
        Assert.Equal("enabled", manager.GetStatus().Tweaks.Single(item => item.Id == "hags").ObservedState);

        var disabled = manager.Apply("hags", new ApplyWindowsTweakRequest(false, true, true));
        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "hags");

        Assert.True(disabled.Success);
        Assert.Equal("inferred_disabled", status.ObservedState);
        Assert.False(status.RollbackBackupAvailable);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void GroupPolicyBlockedHagsHelperDoesNotPromptForRollback()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingHagsAdapter(journal, new RegistryValueSnapshot(true, 4, NumericValue: 1))
        {
            EnableFailure = new HagsHelperBlockedException(
                "A Política de Grupo bloqueou o helper (código 1260). Nenhuma alteração foi aplicada.",
                new System.ComponentModel.Win32Exception(1260)),
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply("hags", new ApplyWindowsTweakRequest(true, true, true));

        Assert.False(result.Success);
        Assert.False(result.Enabled);
        Assert.Contains("Política de Grupo", result.Message);
        Assert.Equal(0, adapter.DisableCount);
        Assert.Equal(0, adapter.RestoreCount);
        Assert.Empty(journal.Read());
    }

    [Theory]
    [InlineData("high-performance-power-plan")]
    public void EnablingPersistsBackupBeforeMutationAndDisablingRestoresIt(string tweakId)
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal);
        var manager = new WindowsTweakManager(adapter, journal);
        var confirmed = new ApplyWindowsTweakRequest(true, true, true);

        var enabled = manager.Apply(tweakId, confirmed);

        Assert.True(enabled.Success);
        Assert.True(adapter.BackupExistedWhenEnabled);
        Assert.True(manager.GetStatus().Tweaks.Single(item => item.Id == tweakId).Enabled);

        var disabled = manager.Apply(tweakId, confirmed with { Enabled = false });

        Assert.True(disabled.Success);
        Assert.Equal("mock-original", adapter.RestoredSnapshot);
        Assert.False(manager.GetStatus().Tweaks.Single(item => item.Id == tweakId).Enabled);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void MissingConfirmationOrBackupAcknowledgementBlocksMutation(bool confirmed, bool backupAcknowledged)
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal);
        var manager = new WindowsTweakManager(adapter, journal);

        Assert.Throws<ApiException>(() => manager.Apply(
            "windows-game-mode",
            new ApplyWindowsTweakRequest(true, confirmed, backupAcknowledged)));
        Assert.False(adapter.WasEnabled);
    }

    [Fact]
    public void UnsupportedAdminTweakFailsClosedWithoutCallingAdapterMutation()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal) { Available = false };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "hags",
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.False(result.Success);
        Assert.False(adapter.WasEnabled);
        Assert.Empty(journal.Read());
    }

    [Fact]
    public void FailedEnableRestoresOriginalAndRemovesBackup()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal)
        {
            EnableFailure = new InvalidOperationException("O Windows não oferece suporte ao plano."),
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            "high-performance-power-plan",
            new ApplyWindowsTweakRequest(true, true, true)));

        Assert.Equal("TWEAK_OPERATION_FAILED", error.Code);
        Assert.Contains("estado original foi restaurado", error.Message);
        Assert.Equal("mock-original", adapter.RestoredSnapshot);
        Assert.Empty(journal.Read());
        Assert.False(manager.GetStatus().Tweaks.Single(item => item.Id == "high-performance-power-plan").Enabled);
    }

    [Fact]
    public void CancelledElevationRemovesUnusedBackupWithoutStartingRollbackPrompt()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingHagsAdapter(journal, new RegistryValueSnapshot(false, 0))
        {
            EnableFailure = new OperationCanceledException("UAC cancelado."),
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "hags",
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.False(result.Success);
        Assert.False(result.Enabled);
        Assert.Contains("cancelada", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, adapter.RestoreCount);
        Assert.Empty(journal.Read());
    }

    [Theory]
    [InlineData("high-performance-power-plan")]
    public void EnableAlreadySatisfiedByWindowsDoesNotWriteBackup(string tweakId)
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal) { DesiredStateAlreadyEnabled = true };
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            tweakId,
            new ApplyWindowsTweakRequest(true, true, true));

        Assert.True(result.Success);
        Assert.False(result.Enabled);
        Assert.Contains("nenhuma alteração foi aplicada", result.Message);
        Assert.Empty(journal.Read());
        Assert.False(adapter.WasEnabled);
    }

    [Fact]
    public void ExistingGameModeValueIsCapturedAndNotChangedWhenItWasAlreadyTheOriginal()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingGameModeAdapter(journal, new RegistryValueSnapshot(true, 4, NumericValue: 1));
        var manager = new WindowsTweakManager(adapter, journal);

        var result = manager.Apply(
            "windows-game-mode",
            new ApplyWindowsTweakRequest(false, true, true));

        Assert.True(result.Success);
        Assert.True(result.Enabled);
        var status = manager.GetStatus().Tweaks.Single(item => item.Id == "windows-game-mode");
        Assert.Equal("enabled", status.ObservedState);
        Assert.False(status.RollbackBackupAvailable);
        Assert.True(status.OriginalSnapshotAvailable);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void HighPerformanceDetectionMatchesTheReadOnlyActivePowerScheme()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var adapter = new WindowsTweakAdapter();
        var activeScheme = JsonSerializer.Deserialize<Guid>(
            adapter.CaptureOriginalState("high-performance-power-plan"));

        Assert.Equal(
            activeScheme == Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
            adapter.IsDesiredEnabledState("high-performance-power-plan"));
    }

    [Fact]
    public void StatusRemovesBackupWhenWindowsIsAlreadyAtOriginalState()
    {
        var journal = new InMemoryTweakJournal();
        var snapshots = new InMemoryOriginalSnapshotStore();
        var adapter = new RecordingTweakAdapter(journal) { OriginalStateRestored = true };
        var legacySnapshot = new WindowsTweakOriginalState(
            "high-performance-power-plan",
            "\"8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c\"",
            DateTimeOffset.UtcNow);
        journal.Save(legacySnapshot);
        var manager = new WindowsTweakManager(adapter, journal, snapshots);

        var status = manager.GetStatus();

        Assert.False(status.Tweaks.Single(item => item.Id == "high-performance-power-plan").Enabled);
        Assert.Empty(journal.Read());
        Assert.Equal(legacySnapshot, Assert.Single(snapshots.Read()).Value);
    }

    [Fact]
    public void FailedEnableKeepsBackupWhenRollbackCannotBeVerified()
    {
        var journal = new InMemoryTweakJournal();
        var adapter = new RecordingTweakAdapter(journal)
        {
            EnableFailure = new InvalidOperationException("Enable failed."),
            RestoreFailure = new IOException("Rollback failed."),
        };
        var manager = new WindowsTweakManager(adapter, journal);

        var error = Assert.Throws<ApiException>(() => manager.Apply(
            "high-performance-power-plan",
            new ApplyWindowsTweakRequest(true, true, true)));

        Assert.Equal("TWEAK_OPERATION_FAILED", error.Code);
        Assert.Contains("backup permanece salvo", error.Message);
        using var detailsJson = JsonDocument.Parse(JsonSerializer.Serialize(error.Details));
        Assert.Equal("IOException", detailsJson.RootElement.GetProperty("rollbackError").GetString());
        Assert.Contains("high-performance-power-plan", journal.Read().Keys);
    }

    [Fact]
    public void GameExecutableTweaksPersistAndRestoreOnlyTheSelectedApplicationState()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            var journal = new InMemoryTweakJournal();
            var snapshots = new InMemoryOriginalSnapshotStore();
            var adapter = new RecordingGameExecutableTweakAdapter();
            var manager = new WindowsTweakManager(adapter, journal, snapshots);
            var request = new ApplyWindowsTweakRequest(true, true, true);

            var initial = manager.GetGameExecutableStatus("sample.exe", path);
            Assert.All(initial.Tweaks, status => Assert.True(status.Available));
            Assert.All(initial.Tweaks, status => Assert.Equal("disabled", status.ObservedState));

            var enabled = manager.ApplyToGameExecutable("sample.exe", path, "high-performance-gpu", request);

            Assert.True(enabled.Success);
            Assert.Equal("enabled", adapter.GetObservedGameExecutableTweakState("high-performance-gpu", path));
            Assert.Contains(journal.Read().Keys, key => key.StartsWith("per-game|high-performance-gpu|", StringComparison.Ordinal));
            var originalSnapshot = snapshots.Read().Single(entry =>
                entry.Key.StartsWith("per-game|high-performance-gpu|", StringComparison.Ordinal)).Value;

            var disabled = manager.ApplyToGameExecutable(
                "sample.exe", path, "high-performance-gpu", request with { Enabled = false });

            Assert.True(disabled.Success);
            Assert.Equal("disabled", adapter.GetObservedGameExecutableTweakState("high-performance-gpu", path));
            Assert.Empty(journal.Read());
            Assert.Equal(originalSnapshot, snapshots.Read().Single(entry =>
                entry.Key.StartsWith("per-game|high-performance-gpu|", StringComparison.Ordinal)).Value);
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    [Fact]
    public void GameExecutableTweakPreservesAValueThatWasAlreadySetBeforeFirstCapture()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            var journal = new InMemoryTweakJournal();
            var adapter = new RecordingGameExecutableTweakAdapter();
            adapter.SetGameExecutableTweakEnabled("disable-fullscreen-optimizations", path, true);
            var manager = new WindowsTweakManager(adapter, journal);
            var initial = manager.GetGameExecutableStatus("sample.exe", path);
            Assert.All(initial.Tweaks, status => Assert.True(status.OriginalSnapshotAvailable));

            var disabled = manager.ApplyToGameExecutable(
                "sample.exe",
                path,
                "disable-fullscreen-optimizations",
                new ApplyWindowsTweakRequest(false, true, true));

            Assert.True(disabled.Success);
            Assert.True(disabled.Enabled);
            Assert.Equal("enabled", adapter.GetObservedGameExecutableTweakState("disable-fullscreen-optimizations", path));
            Assert.Empty(journal.Read());
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    [Fact]
    public void InterruptedRunRecoveryRestoresPerGameSnapshotBeforeClearingJournal()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            var journal = new InMemoryTweakJournal();
            var adapter = new RecordingGameExecutableTweakAdapter();
            var manager = new WindowsTweakManager(adapter, journal);
            Assert.True(manager.ApplyToGameExecutable(
                "sample.exe",
                path,
                "high-performance-gpu",
                new ApplyWindowsTweakRequest(true, true, true)).Success);

            new WindowsTweakManager(adapter, journal).RestoreExperimentalTweaks();

            Assert.Equal("disabled", adapter.GetObservedGameExecutableTweakState("high-performance-gpu", path));
            Assert.Empty(journal.Read());
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    [Fact]
    public void InterruptedRunRecoveryKeepsPerGameSnapshotWhenRestorationFails()
    {
        var path = CreateTemporaryExecutable();
        try
        {
            var journal = new InMemoryTweakJournal();
            var adapter = new RecordingGameExecutableTweakAdapter
            {
                RestoreFailure = new IOException("Registry restore failed.")
            };
            var manager = new WindowsTweakManager(adapter, journal);
            Assert.True(manager.ApplyToGameExecutable(
                "sample.exe",
                path,
                "high-performance-gpu",
                new ApplyWindowsTweakRequest(true, true, true)).Success);
            var backupKey = Assert.Single(journal.Read().Keys);

            Assert.Throws<InvalidOperationException>(() => manager.RestoreExperimentalTweaks());

            Assert.Contains(backupKey, journal.Read().Keys);
            Assert.Equal("enabled", adapter.GetObservedGameExecutableTweakState("high-performance-gpu", path));
        }
        finally
        {
            DeleteTemporaryExecutable(path);
        }
    }

    private static string CreateTemporaryExecutable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-game-tweak-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sample.exe");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static void DeleteTemporaryExecutable(string path)
    {
        File.Delete(path);
        Directory.Delete(Path.GetDirectoryName(path)!);
    }

    [Fact]
    public void JsonJournalPersistsAndRemovesTheOriginalState()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), "test-artifacts", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "tweak-state.json");
        try
        {
            var journal = new JsonFileWindowsTweakJournal(path);
            var original = new WindowsTweakOriginalState(
                "high-performance-power-plan", """{"activeGuid":"00000000-0000-0000-0000-000000000001"}""",
                DateTimeOffset.UtcNow);

            journal.Save(original);
            Assert.Equal(original, Assert.Single(journal.Read()).Value);
            journal.Remove(original.Id);
            Assert.Empty(journal.Read());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class RecordingTweakAdapter(InMemoryTweakJournal journal) : IWindowsTweakAdapter
    {
        public bool Available { get; set; } = true;
        public bool BackupExistedWhenEnabled { get; private set; }
        public bool WasEnabled { get; private set; }
        public string? RestoredSnapshot { get; private set; }
        public Exception? EnableFailure { get; init; }
        public Exception? RestoreFailure { get; init; }
        public bool OriginalStateRestored { get; set; }
        public bool DesiredStateAlreadyEnabled { get; init; }
        public string ObservedState { get; set; } = "unknown";

        public string GetObservedState(string id) => ObservedState;
        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = Available ? null : "helper unavailable";
            return Available;
        }

        public string CaptureOriginalState(string id) => "mock-original";
        public bool IsOriginalState(string id, string snapshotJson) => OriginalStateRestored;
        public bool IsDesiredEnabledState(string id) => DesiredStateAlreadyEnabled;
        public void Enable(string id)
        {
            BackupExistedWhenEnabled = journal.Read().ContainsKey(id);
            WasEnabled = true;
            if (EnableFailure is not null) throw EnableFailure;
        }
        public void Restore(string id, string snapshotJson)
        {
            if (RestoreFailure is not null) throw RestoreFailure;
            RestoredSnapshot = snapshotJson;
            OriginalStateRestored = true;
        }
    }

    private sealed class RecordingPrioritySeparationAdapter(
        InMemoryTweakJournal journal,
        long? initialValue) : IWindowsTweakAdapter
    {
        public long? CurrentValue { get; private set; } = initialValue;
        public bool BackupExistedWhenSet { get; private set; }
        public Exception? SetFailure { get; init; }
        public Exception? RestoreFailure { get; init; }

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = id == "win32-priority-separation" ? null : "not allowlisted";
            return limitation is null;
        }

        public string GetObservedState(string id) =>
            CurrentValue is 0x26 or 0x2A ? "enabled" :
            CurrentValue is null ? "system_default" : "disabled";

        public long? GetObservedValue(string id) => CurrentValue;

        public string CaptureOriginalState(string id) =>
            JsonSerializer.Serialize(CurrentValue is { } value
                ? new RegistryValueSnapshot(true, 4, NumericValue: value)
                : new RegistryValueSnapshot(false, 0));

        public bool IsOriginalState(string id, string snapshotJson) =>
            CaptureOriginalState(id) == snapshotJson;

        public void SetRegistryValue(string id, long value)
        {
            BackupExistedWhenSet = journal.Read().ContainsKey(id);
            if (SetFailure is not null)
                throw SetFailure;
            CurrentValue = value;
        }

        public void Restore(string id, string snapshotJson)
        {
            if (RestoreFailure is not null)
                throw RestoreFailure;
            var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
            CurrentValue = snapshot.Exists ? snapshot.NumericValue : null;
        }

        public void Enable(string id) => throw new NotSupportedException();
    }

    private sealed class RecordingMachineRegistryTweakAdapter(
        InMemoryTweakJournal journal,
        string supportedId,
        long? initialValue) : IWindowsTweakAdapter
    {
        public long? CurrentValue { get; private set; } = initialValue;
        public bool BackupExistedWhenSet { get; private set; }
        public Exception? SetFailure { get; init; }

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = id == supportedId ? null : "not allowlisted";
            return limitation is null;
        }

        public string GetObservedState(string id)
        {
            if (id != supportedId || CurrentValue is not { } value ||
                !RegistryTweakDefinitions.TryGet(id, out var definition))
                return "system_default";
            return definition.Allows(value) ? "enabled" : "disabled";
        }

        public long? GetObservedValue(string id) => id == supportedId ? CurrentValue : null;

        public string CaptureOriginalState(string id) =>
            JsonSerializer.Serialize(CurrentValue is { } value
                ? new RegistryValueSnapshot(true, 4, NumericValue: value)
                : new RegistryValueSnapshot(false, 0));

        public bool IsOriginalState(string id, string snapshotJson) =>
            CaptureOriginalState(id) == snapshotJson;

        public bool IsDesiredEnabledState(string id) => GetObservedState(id) == "enabled";

        public void SetRegistryValue(string id, long value)
        {
            BackupExistedWhenSet = journal.Read().ContainsKey(id);
            if (SetFailure is not null)
                throw SetFailure;
            CurrentValue = value;
        }

        public void Restore(string id, string snapshotJson)
        {
            var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
            CurrentValue = snapshot.Exists ? snapshot.NumericValue : null;
        }

        public void Enable(string id) => throw new NotSupportedException();
    }

    private sealed class RecordingGameExecutableTweakAdapter : IWindowsTweakAdapter
    {
        private sealed record Snapshot(string ExecutablePath, string State);
        private readonly Dictionary<(string Id, string Path), string> _states = new();
        public Exception? RestoreFailure { get; init; }

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = "not an independent system tweak";
            return false;
        }

        public bool IsGameExecutableTweakAvailable(string id, string executablePath, out string? limitation)
        {
            limitation = File.Exists(executablePath) ? null : "executable missing";
            return PerGameIds.Contains(id, StringComparer.Ordinal) && limitation is null;
        }

        public string GetObservedState(string id) => "unknown";

        public string GetObservedGameExecutableTweakState(string id, string executablePath) =>
            _states.TryGetValue((id, executablePath), out var state) ? state : "disabled";

        public string CaptureOriginalState(string id) => throw new NotSupportedException();

        public string CaptureGameExecutableTweakState(string id, string executablePath) =>
            JsonSerializer.Serialize(new Snapshot(
                executablePath,
                GetObservedGameExecutableTweakState(id, executablePath)));

        public bool IsOriginalState(string id, string snapshotJson) => false;

        public bool IsOriginalGameExecutableTweakState(string id, string snapshotJson)
        {
            var snapshot = JsonSerializer.Deserialize<Snapshot>(snapshotJson)!;
            return GetObservedGameExecutableTweakState(id, snapshot.ExecutablePath) == snapshot.State;
        }

        public bool IsGameExecutableSnapshotDesiredState(string id, string snapshotJson, bool enabled)
        {
            var snapshot = JsonSerializer.Deserialize<Snapshot>(snapshotJson)!;
            return (snapshot.State == "enabled") == enabled;
        }

        public void SetGameExecutableTweakEnabled(string id, string executablePath, bool enabled) =>
            _states[(id, executablePath)] = enabled ? "enabled" : "disabled";

        public void RestoreGameExecutableTweakState(string id, string snapshotJson)
        {
            if (RestoreFailure is not null)
                throw RestoreFailure;
            var snapshot = JsonSerializer.Deserialize<Snapshot>(snapshotJson)!;
            _states[(id, snapshot.ExecutablePath)] = snapshot.State;
        }

        public void Enable(string id) => throw new NotSupportedException();
        public void Restore(string id, string snapshotJson) => throw new NotSupportedException();

        private static readonly string[] PerGameIds =
        [
            "high-performance-gpu",
            "disable-fullscreen-optimizations"
        ];
    }

    private sealed class InMemoryTweakJournal : IWindowsTweakJournal
    {
        private readonly Dictionary<string, WindowsTweakOriginalState> _states = new(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read() =>
            new Dictionary<string, WindowsTweakOriginalState>(_states, StringComparer.Ordinal);
        public void Save(WindowsTweakOriginalState state) => _states[state.Id] = state;
        public void Remove(string id) => _states.Remove(id);
    }

    private sealed class InMemoryOriginalSnapshotStore : IOriginalTweakSnapshotStore
    {
        private readonly Dictionary<string, WindowsTweakOriginalState> _states = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read() =>
            new Dictionary<string, WindowsTweakOriginalState>(_states, StringComparer.Ordinal);

        public WindowsTweakOriginalState SaveIfAbsent(WindowsTweakOriginalState state)
        {
            if (!_states.TryGetValue(state.Id, out var existing))
                _states.Add(state.Id, state);
            return _states[state.Id];
        }
    }

    private sealed class FailingOriginalSnapshotStore : IOriginalTweakSnapshotStore
    {
        public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read() =>
            new Dictionary<string, WindowsTweakOriginalState>(StringComparer.Ordinal);

        public WindowsTweakOriginalState SaveIfAbsent(WindowsTweakOriginalState state) =>
            throw new IOException("snapshot store unavailable");
    }

    private sealed class RecordingExperimentalRegistryAdapter(
        GameDvrSnapshot? gameDvr,
        RegistryValueSnapshot? backgroundApps,
        RegistryValueSnapshot? visualEffects = null) : IWindowsTweakAdapter
    {
        private GameDvrSnapshot? _gameDvr = gameDvr;
        private RegistryValueSnapshot? _backgroundApps = backgroundApps;
        private RegistryValueSnapshot? _visualEffects = visualEffects;

        public Exception? RestoreFailure { get; init; }
        public GameDvrSnapshot? GameDvr => _gameDvr;
        public RegistryValueSnapshot? BackgroundApps => _backgroundApps;
        public RegistryValueSnapshot? VisualEffects => _visualEffects;

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = null;
            return true;
        }

        public string GetObservedState(string id) => id switch
        {
            "game-bar-dvr-disable" => _gameDvr is null
                ? "unknown"
                : WindowsTweakAdapter.MapGameDvrState(_gameDvr),
            "disable-background-apps-hkcu" => _backgroundApps is null
                ? "unknown"
                : !_backgroundApps.Exists
                    ? "disabled"
                    : _backgroundApps.Kind != 4 || _backgroundApps.NumericValue is not (0 or 1)
                        ? "unknown"
                        : _backgroundApps.NumericValue == 1 ? "enabled" : "disabled",
            "visual-effects-performance" => _visualEffects is null
                ? "unknown"
                : WindowsTweakAdapter.MapVisualEffectsState(
                    _visualEffects.Exists,
                    _visualEffects.Kind,
                    _visualEffects.NumericValue),
            _ => "unknown"
        };

        public string CaptureOriginalState(string id) => id switch
        {
            "game-bar-dvr-disable" => JsonSerializer.Serialize(_gameDvr),
            "disable-background-apps-hkcu" => JsonSerializer.Serialize(_backgroundApps),
            "visual-effects-performance" => JsonSerializer.Serialize(_visualEffects),
            _ => throw new InvalidOperationException("Unexpected tweak.")
        };

        public bool IsOriginalState(string id, string snapshotJson) =>
            CaptureOriginalState(id) == snapshotJson;

        public bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled)
        {
            if (id != "visual-effects-performance")
                return false;
            var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson);
            if (snapshot is null)
                return false;
            var state = WindowsTweakAdapter.MapVisualEffectsState(
                snapshot.Exists,
                snapshot.Kind,
                snapshot.NumericValue);
            return enabled
                ? state == "enabled"
                : state is "disabled" or "system_default";
        }

        public void Enable(string id)
        {
            if (id == "game-bar-dvr-disable")
            {
                _gameDvr = new GameDvrSnapshot(
                    new RegistryValueSnapshot(true, 4, NumericValue: 0),
                    new RegistryValueSnapshot(true, 4, NumericValue: 0));
                return;
            }

            if (id == "disable-background-apps-hkcu")
            {
                _backgroundApps = new RegistryValueSnapshot(true, 4, NumericValue: 1);
                return;
            }
            if (id == "visual-effects-performance")
            {
                _visualEffects = new RegistryValueSnapshot(true, 4, NumericValue: 2);
                return;
            }

            throw new InvalidOperationException("Unexpected tweak.");
        }

        public void Disable(string id)
        {
            if (id == "game-bar-dvr-disable")
            {
                _gameDvr = new GameDvrSnapshot(
                    new RegistryValueSnapshot(true, 4, NumericValue: 1),
                    new RegistryValueSnapshot(true, 4, NumericValue: 1));
                return;
            }

            if (id == "disable-background-apps-hkcu")
            {
                _backgroundApps = new RegistryValueSnapshot(true, 4, NumericValue: 0);
                return;
            }
            if (id == "visual-effects-performance")
            {
                _visualEffects = new RegistryValueSnapshot(true, 4, NumericValue: 0);
                return;
            }

            throw new InvalidOperationException("Unexpected tweak.");
        }

        public void Restore(string id, string snapshotJson)
        {
            if (RestoreFailure is not null)
                throw RestoreFailure;

            if (id == "game-bar-dvr-disable")
                _gameDvr = JsonSerializer.Deserialize<GameDvrSnapshot>(snapshotJson);
            else if (id == "disable-background-apps-hkcu")
                _backgroundApps = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson);
            else if (id == "visual-effects-performance")
                _visualEffects = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson);
            else
                throw new InvalidOperationException("Unexpected tweak.");
        }
    }

    private sealed class RecordingHagsAdapter(
        InMemoryTweakJournal journal,
        RegistryValueSnapshot initialSnapshot) : IWindowsTweakAdapter
    {
        private RegistryValueSnapshot _currentSnapshot = initialSnapshot;

        public Exception? DisableFailure { get; init; }
        public Exception? EnableFailure { get; init; }
        public int DisableCount { get; private set; }
        public int RestoreCount { get; private set; }

        public string GetObservedState(string id) => MapSnapshotState(_currentSnapshot);
        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = null;
            return true;
        }

        public string CaptureOriginalState(string id) => JsonSerializer.Serialize(_currentSnapshot);
        public bool IsOriginalState(string id, string snapshotJson) =>
            JsonSerializer.Serialize(_currentSnapshot) == snapshotJson;
        public bool IsDesiredEnabledState(string id) => GetObservedState(id) == "enabled";
        public bool IsDesiredDisabledState(string id) => GetObservedState(id) is "disabled" or "inferred_disabled";
        public bool IsHagsSnapshotDisabled(string snapshotJson)
        {
            var snapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
            return !snapshot.Exists || snapshot.Kind == 4 && snapshot.NumericValue == 1;
        }

        public void Enable(string id)
        {
            Assert.True(journal.Read().ContainsKey(id));
            if (EnableFailure is not null) throw EnableFailure;
            _currentSnapshot = new RegistryValueSnapshot(true, 4, NumericValue: 2);
        }

        public void Disable(string id)
        {
            DisableCount++;
            Assert.True(journal.Read().ContainsKey(id));
            if (DisableFailure is not null) throw DisableFailure;
            _currentSnapshot = new RegistryValueSnapshot(true, 4, NumericValue: 1);
        }

        public void Restore(string id, string snapshotJson)
        {
            RestoreCount++;
            _currentSnapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
        }

        private static string MapSnapshotState(RegistryValueSnapshot snapshot) =>
            !snapshot.Exists ? "inferred_disabled" :
            snapshot.Kind != 4 ? "unknown" :
            snapshot.NumericValue switch
            {
                1 => "disabled",
                2 => "enabled",
                _ => "unknown"
            };
    }

    private sealed class RecordingGameModeAdapter(
        InMemoryTweakJournal journal,
        RegistryValueSnapshot initialSnapshot) : IWindowsTweakAdapter
    {
        private RegistryValueSnapshot _currentSnapshot = initialSnapshot;

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = null;
            return true;
        }

        public string GetObservedState(string id) =>
            id == "windows-game-mode"
                ? WindowsTweakAdapter.MapGameModeRegistryValue(
                    _currentSnapshot.Exists,
                    _currentSnapshot.Kind,
                    _currentSnapshot.NumericValue)
                : "unknown";

        public string CaptureOriginalState(string id) => JsonSerializer.Serialize(_currentSnapshot);
        public bool IsOriginalState(string id, string snapshotJson) =>
            JsonSerializer.Serialize(_currentSnapshot) == snapshotJson;
        public bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled)
        {
            var original = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
            return enabled
                ? original.Exists && original.Kind == 4 && original.NumericValue == 1
                : !original.Exists || original.Kind == 4 && original.NumericValue == 0;
        }

        public void Enable(string id)
        {
            Assert.True(journal.Read().ContainsKey(id));
            _currentSnapshot = new RegistryValueSnapshot(true, 4, NumericValue: 1);
        }

        public void Disable(string id)
        {
            Assert.True(journal.Read().ContainsKey(id));
            _currentSnapshot = new RegistryValueSnapshot(true, 4, NumericValue: 0);
        }

        public void Restore(string id, string snapshotJson) =>
            _currentSnapshot = JsonSerializer.Deserialize<RegistryValueSnapshot>(snapshotJson)!;
    }

    private sealed class RecordingDiagTrackAdapter(
        InMemoryTweakJournal journal,
        DiagTrackServiceSnapshot initialSnapshot) : IWindowsTweakAdapter
    {
        private DiagTrackServiceSnapshot _currentSnapshot = initialSnapshot;

        public Exception? EnableFailure { get; init; }
        public int EnableWithSnapshotCount { get; private set; }
        public int RestoreCount { get; private set; }
        public bool BackupExistedWhenPaused { get; private set; }
        public DiagTrackServiceSnapshot CurrentSnapshot => _currentSnapshot;

        public string GetObservedState(string id) =>
            WindowsTweakAdapter.MapDiagTrackServiceState(_currentSnapshot.StartType, _currentSnapshot.WasRunning);

        public bool IsAvailable(string id, out string? limitation)
        {
            limitation = null;
            return true;
        }

        public string CaptureOriginalState(string id) => JsonSerializer.Serialize(_currentSnapshot);
        public bool IsOriginalState(string id, string snapshotJson) =>
            _currentSnapshot == JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson);
        public bool IsSnapshotDesiredState(string id, string snapshotJson, bool enabled)
        {
            var snapshot = JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson)!;
            var isPaused = snapshot.StartType == 4 && !snapshot.WasRunning;
            return isPaused == enabled;
        }

        public void Enable(string id) => throw new NotSupportedException();

        public void EnableWithSnapshot(string id, string snapshotJson)
        {
            EnableWithSnapshotCount++;
            BackupExistedWhenPaused = journal.Read().ContainsKey(id);
            if (EnableFailure is not null)
                throw EnableFailure;
            _currentSnapshot = new DiagTrackServiceSnapshot(4, false);
        }

        public void Restore(string id, string snapshotJson)
        {
            RestoreCount++;
            _currentSnapshot = JsonSerializer.Deserialize<DiagTrackServiceSnapshot>(snapshotJson)!;
        }
    }
}
