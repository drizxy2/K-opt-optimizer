using System.Text.Json;
using KOpt.Api.Models;
using Microsoft.Extensions.Logging;

namespace KOpt.Api.Services;

public interface IEulaConsentStore
{
    EulaConsentStatus GetStatus();
    EulaConsentStatus Accept(string? version);
}

public sealed class JsonFileEulaConsentStore : IEulaConsentStore
{
    public const string CurrentVersion = "1.1";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly ILogger<JsonFileEulaConsentStore> _logger;

    public JsonFileEulaConsentStore(
        ILogger<JsonFileEulaConsentStore> logger,
        string filePath)
    {
        _logger = logger;
        FilePath = filePath;
    }

    public string FilePath { get; }

    public EulaConsentStatus GetStatus()
    {
        lock (_gate)
        {
            var record = ReadRecord();
            var accepted = record?.Version == CurrentVersion;
            return new EulaConsentStatus(
                accepted,
                CurrentVersion,
                record?.Version,
                record?.AcceptedAt);
        }
    }

    public EulaConsentStatus Accept(string? version)
    {
        if (!string.Equals(version, CurrentVersion, StringComparison.Ordinal))
        {
            throw ApiException.Validation(
                "A versão do termo enviada não corresponde à versão atual.",
                new { expectedVersion = CurrentVersion });
        }

        lock (_gate)
        {
            var record = new EulaConsentRecord(CurrentVersion, DateTimeOffset.UtcNow);
            Persist(record);
            return new EulaConsentStatus(true, CurrentVersion, record.Version, record.AcceptedAt);
        }
    }

    private EulaConsentRecord? ReadRecord()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var record = JsonSerializer.Deserialize<EulaConsentRecord>(json, SerializerOptions);
            if (record is null ||
                string.IsNullOrWhiteSpace(record.Version) ||
                record.AcceptedAt == default)
            {
                throw new InvalidDataException("O registro de consentimento está incompleto.");
            }

            return record;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _logger.LogError(ex, "EULA consent file '{Path}' could not be read.", FilePath);
            throw ApiException.StorageUnavailable(
                "Não foi possível verificar o registro de aceitação do termo.",
                new { reason = ex.GetType().Name });
        }
    }

    private void Persist(EulaConsentRecord record)
    {
        var tempPath = FilePath + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(tempPath, JsonSerializer.Serialize(record, SerializerOptions));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            TryDelete(tempPath);
            _logger.LogError(ex, "EULA consent file '{Path}' could not be written.", FilePath);
            throw ApiException.PersistenceFailure(
                "Não foi possível salvar a aceitação do termo.",
                new { reason = ex.GetType().Name });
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
