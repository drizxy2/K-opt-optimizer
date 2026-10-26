using KOpt.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KOpt.Api.Tests;

public sealed class ProcessActionManagerTests
{
    [Fact]
    public void ApplyGameSessionActions_WhenJournalCannotPersist_FailsClosedBeforeMutation()
    {
        var journal = new MemoryProcessStateJournal { FailOnSave = true };
        using var manager = new ProcessActionManager(
            NullLogger<ProcessActionManager>.Instance,
            journal);
        var actions = manager.ApplyGameSessionActions(
            1234,
            "game.exe",
            "all",
            "high");

        var action = Assert.Single(actions);
        Assert.False(action.Success);
        Assert.Equal("process_state_journal", action.ActionType);
    }

    [Fact]
    public void JsonFileJournal_RoundTripsPendingRestorationState()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kopt-journal-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "process-state.json");
        try
        {
            var journal = new JsonFileProcessStateJournal(path);
            var expected = new[]
            {
                new ProcessStateJournalEntry(
                    1234,
                    "game.exe",
                    DateTimeOffset.Parse("2026-10-01T00:00:00Z"),
                    "Normal",
                    15,
                    RestorePriority: true,
                    RestoreAffinity: true)
            };

            journal.Save(expected);

            Assert.Equal(expected, journal.Load());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private sealed class MemoryProcessStateJournal : IProcessStateJournal
    {
        public bool FailOnSave { get; init; }
        public IReadOnlyList<ProcessStateJournalEntry> Load() => Array.Empty<ProcessStateJournalEntry>();

        public void Save(IReadOnlyList<ProcessStateJournalEntry> entries)
        {
            if (FailOnSave)
            {
                throw new IOException("Simulated journal write failure.");
            }
        }
    }
}
