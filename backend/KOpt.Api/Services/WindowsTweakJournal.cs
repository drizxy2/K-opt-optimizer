using System.Text.Json;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IWindowsTweakJournal
{
    IReadOnlyDictionary<string, WindowsTweakOriginalState> Read();
    void Save(WindowsTweakOriginalState state);
    void Remove(string id);
}

public sealed class JsonFileWindowsTweakJournal(string filePath) : IWindowsTweakJournal
{
    private readonly object _gate = new();
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read()
    {
        lock (_gate)
        {
            if (!File.Exists(filePath))
                return new Dictionary<string, WindowsTweakOriginalState>(StringComparer.Ordinal);

            var data = JsonSerializer.Deserialize<Dictionary<string, WindowsTweakOriginalState>>(
                File.ReadAllText(filePath), _jsonOptions);
            return data is null
                ? throw new InvalidDataException("O diário de restauração dos ajustes está vazio ou inválido.")
                : new Dictionary<string, WindowsTweakOriginalState>(data, StringComparer.Ordinal);
        }
    }

    public void Save(WindowsTweakOriginalState state)
    {
        lock (_gate)
        {
            var entries = new Dictionary<string, WindowsTweakOriginalState>(Read(), StringComparer.Ordinal)
            {
                [state.Id] = state
            };
            Write(entries);
            if (!Read().TryGetValue(state.Id, out var persisted) || persisted != state)
                throw new IOException("Não foi possível verificar o backup persistido do ajuste.");
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            var entries = new Dictionary<string, WindowsTweakOriginalState>(Read(), StringComparer.Ordinal);
            entries.Remove(id);
            Write(entries);
        }
    }

    private void Write(Dictionary<string, WindowsTweakOriginalState> entries)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries, _jsonOptions));
            if (File.Exists(filePath))
                File.Replace(temporary, filePath, null);
            else
                File.Move(temporary, filePath);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
