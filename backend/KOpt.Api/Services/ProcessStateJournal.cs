using System.Text.Json;

namespace KOpt.Api.Services;

public sealed record ProcessStateJournalEntry(
    int Pid,
    string Executable,
    DateTimeOffset StartTimeUtc,
    string? OriginalPriority,
    long? OriginalAffinity,
    bool RestorePriority,
    bool RestoreAffinity
);

public interface IProcessStateJournal
{
    IReadOnlyList<ProcessStateJournalEntry> Load();
    void Save(IReadOnlyList<ProcessStateJournalEntry> entries);
}

public sealed class JsonFileProcessStateJournal : IProcessStateJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _path;

    public JsonFileProcessStateJournal(string path)
    {
        _path = path;
    }

    public IReadOnlyList<ProcessStateJournalEntry> Load()
    {
        if (!File.Exists(_path))
        {
            return Array.Empty<ProcessStateJournalEntry>();
        }

        using var stream = File.OpenRead(_path);
        return JsonSerializer.Deserialize<List<ProcessStateJournalEntry>>(stream, JsonOptions)
            ?? throw new InvalidDataException("O diário de restauração de processos está vazio ou inválido.");
    }

    public void Save(IReadOnlyList<ProcessStateJournalEntry> entries)
    {
        var directory = Path.GetDirectoryName(_path)
            ?? throw new InvalidOperationException("O caminho do diário de processos não tem diretório.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, entries, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
