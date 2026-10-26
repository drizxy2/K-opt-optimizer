using System.Text.Json;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IPreferencesStore
{
    /// <summary>Leitura do último estado conhecido, carregando o arquivo na primeira chamada.</summary>
    PreferencesSnapshot Read();

    /// <summary>
    /// Aplica a mutação sob lock, grava de forma atômica e devolve o novo estado.
    /// Falhas de escrita lançam PREFERENCES_WRITE_FAILED (500); falhas de leitura
    /// do arquivo existente lançam PREFERENCES_UNAVAILABLE (503).
    /// </summary>
    PreferencesSnapshot Mutate(Func<PreferencesDocument, PreferencesDocument> mutate);
}

public sealed class JsonFilePreferencesStore : IPreferencesStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly ILogger<JsonFilePreferencesStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private PreferencesSnapshot? _snapshot;

    public JsonFilePreferencesStore(ILogger<JsonFilePreferencesStore> logger, string filePath)
    {
        _logger = logger;
        FilePath = filePath;
    }

    public string FilePath { get; }

    public PreferencesSnapshot Read()
    {
        _gate.Wait();
        try
        {
            return EnsureSnapshot();
        }
        finally
        {
            _gate.Release();
        }
    }

    public PreferencesSnapshot Mutate(Func<PreferencesDocument, PreferencesDocument> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        _gate.Wait();
        try
        {
            var current = EnsureSnapshot();
            var document = mutate(current.Document) with { UpdatedAt = DateTimeOffset.UtcNow };
            Persist(document);
            _snapshot = new PreferencesSnapshot(document, PreferencesDefaults.StorageStatusOk);
            return _snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private PreferencesSnapshot EnsureSnapshot()
    {
        if (_snapshot is not null)
        {
            return _snapshot;
        }

        if (!File.Exists(FilePath))
        {
            _snapshot = new PreferencesSnapshot(PreferencesDefaults.Create(), PreferencesDefaults.StorageStatusOk);
            return _snapshot;
        }

        string json;
        try
        {
            json = File.ReadAllText(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Preferences file '{Path}' could not be read.", FilePath);
            throw ApiException.StorageUnavailable(
                "Não foi possível ler o arquivo de preferências.",
                new { path = FilePath, reason = ex.GetType().Name });
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<PreferencesDocument>(json, SerializerOptions);
            if (parsed is null)
            {
                throw new InvalidDataException("O arquivo de preferências não contém um documento válido.");
            }

            if (parsed.SchemaVersion != PreferencesDefaults.SchemaVersion)
            {
                throw new InvalidDataException(
                    $"Versão de esquema {parsed.SchemaVersion} não suportada (esperada: {PreferencesDefaults.SchemaVersion}).");
            }

            var (document, changed) = PreferencesValidator.Sanitize(parsed);
            if (changed)
            {
                _logger.LogWarning(
                    "Preferences file '{Path}' contained values outside the accepted contract; only the valid entries were loaded.",
                    FilePath);
            }

            _snapshot = new PreferencesSnapshot(document, PreferencesDefaults.StorageStatusOk);
            return _snapshot;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Preferences file '{Path}' is invalid; quarantining it and loading defaults.", FilePath);
            TryQuarantine();
            _snapshot = new PreferencesSnapshot(PreferencesDefaults.Create(), PreferencesDefaults.StorageStatusRecovered);
            return _snapshot;
        }
    }

    private void Persist(PreferencesDocument document)
    {
        var tempPath = FilePath + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(document, SerializerOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            TryDelete(tempPath);
            _logger.LogError(ex, "Failed to persist preferences to '{Path}'.", FilePath);
            throw ApiException.PersistenceFailure(
                "Não foi possível salvar as preferências em disco.",
                new { path = FilePath, reason = ex.GetType().Name });
        }
    }

    private void TryQuarantine()
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            var name = Path.GetFileNameWithoutExtension(FilePath);
            var extension = Path.GetExtension(FilePath);
            var timestamp = DateTimeOffset.UtcNow
                .ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
            var quarantinePath = Path.Combine(directory ?? string.Empty, $"{name}.corrupt-{timestamp}{extension}");

            File.Move(FilePath, quarantinePath, overwrite: true);
            _logger.LogInformation("Invalid preferences file quarantined as '{Path}'.", quarantinePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _logger.LogWarning(ex, "Could not quarantine the invalid preferences file '{Path}'.", FilePath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
