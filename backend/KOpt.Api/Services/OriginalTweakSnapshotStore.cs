using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IOriginalTweakSnapshotStore
{
    IReadOnlyDictionary<string, WindowsTweakOriginalState> Read();
    WindowsTweakOriginalState SaveIfAbsent(WindowsTweakOriginalState state);
}

public sealed class JsonFileOriginalTweakSnapshotStore(string filePath) : IOriginalTweakSnapshotStore
{
    private readonly object _gate = new();
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _mutexName = CreateMutexName(filePath);

    public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read()
    {
        lock (_gate)
        {
            if (!File.Exists(filePath))
                return new Dictionary<string, WindowsTweakOriginalState>(StringComparer.Ordinal);

            var data = JsonSerializer.Deserialize<Dictionary<string, WindowsTweakOriginalState>>(
                File.ReadAllText(filePath), _jsonOptions);
            return data is null
                ? throw new InvalidDataException("O arquivo permanente de configurações originais está vazio ou inválido.")
                : new Dictionary<string, WindowsTweakOriginalState>(data, StringComparer.Ordinal);
        }
    }

    public WindowsTweakOriginalState SaveIfAbsent(WindowsTweakOriginalState state)
    {
        lock (_gate)
        {
            using var mutex = new Mutex(initiallyOwned: false, _mutexName);
            var acquired = false;
            try
            {
                try
                {
                    acquired = mutex.WaitOne(TimeSpan.FromSeconds(10));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (!acquired)
                    throw new IOException("Não foi possível obter acesso exclusivo ao arquivo permanente de configurações originais.");

                var entries = new Dictionary<string, WindowsTweakOriginalState>(Read(), StringComparer.Ordinal);
                if (entries.TryGetValue(state.Id, out var existing))
                    return existing;

                entries.Add(state.Id, state);
                Write(entries);
                if (!Read().TryGetValue(state.Id, out var persisted) || persisted != state)
                    throw new IOException("A configuração original permanente não pôde ser verificada.");

                return persisted;
            }
            finally
            {
                if (acquired)
                    mutex.ReleaseMutex();
            }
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

    private static string CreateMutexName(string path)
    {
        var normalizedPath = Path.GetFullPath(path).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        return $"KOpt.OriginalTweakSnapshots.{hash}";
    }
}

internal sealed class InMemoryOriginalTweakSnapshotStore : IOriginalTweakSnapshotStore
{
    private readonly Dictionary<string, WindowsTweakOriginalState> _entries = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, WindowsTweakOriginalState> Read() =>
        new Dictionary<string, WindowsTweakOriginalState>(_entries, StringComparer.Ordinal);

    public WindowsTweakOriginalState SaveIfAbsent(WindowsTweakOriginalState state)
    {
        if (!_entries.TryGetValue(state.Id, out var existing))
            _entries.Add(state.Id, state);

        return _entries[state.Id];
    }
}
