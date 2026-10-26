using System.Collections.Concurrent;
using System.IO.MemoryMappedFiles;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using KOpt.Api.Models;

namespace KOpt.Api.Services;

public interface IFrameTimeTelemetrySource
{
    FrametimeTelemetry Read(int? processId);
}

public sealed class WindowsFrameTimeTelemetrySource(
    ILogger<WindowsFrameTimeTelemetrySource> logger) : IFrameTimeTelemetrySource, IDisposable
{
    private const string SharedMemoryName = "RTSSSharedMemoryV2";
    private static readonly Guid DxgKrnlProvider = new("802ec45a-1e99-4b83-9920-87c98277ba9d");
    private const int DxgKrnlPresentInfoEventId = 0x00b8;
    private const int MaxSamples = 120;
    private readonly object _gate = new();
    private readonly ConcurrentQueue<double> _etwSamples = new();
    private readonly RtssSharedMemoryReader _rtssReader = new();
    private TraceEventSession? _etwSession;
    private int _activeProcessId;
    private long _lastPresentTimestamp;
    private volatile string? _etwFailure;
    private bool _disposed;

    public FrametimeTelemetry Read(int? processId)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (processId is null or <= 0)
            {
                StopEtwLocked();
                _activeProcessId = 0;
                ResetSamplesLocked();
                return CreateUnavailable("no_active_session", "none", "Nenhuma sessão de jogo manual está ativa.");
            }

            if (_activeProcessId != processId.Value)
            {
                StopEtwLocked();
                _activeProcessId = processId.Value;
                _etwFailure = null;
                ResetSamplesLocked();
            }

            var rtss = _rtssReader.Read(processId.Value);
            if (rtss.Available)
            {
                StopEtwLocked();
                return rtss;
            }

            if (_etwSession is null && _etwFailure is null)
            {
                StartEtwLocked(processId.Value);
            }

            if (_etwFailure is not null)
            {
                return CreateUnavailable(
                    "unavailable",
                    "none",
                    $"RTSS não forneceu amostras e a captura ETW falhou: {_etwFailure}");
            }

            var samples = _etwSamples.ToArray();
            return samples.Length == 0
                ? CreateUnavailable("warming_up", "windows_etw_presentmon", "Aguardando eventos reais de apresentação do jogo.")
                : CreateAvailable(samples, "windows_etw_presentmon");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            StopEtwLocked();
            _disposed = true;
        }
    }

    private void StartEtwLocked(int processId)
    {
        if (!OperatingSystem.IsWindows())
        {
            _etwFailure = "ETW está disponível somente no Windows.";
            return;
        }

        TraceEventSession? session = null;
        try
        {
            var sessionName = $"KOpt-FrameTime-{Environment.ProcessId}-{Guid.NewGuid():N}";
            session = new TraceEventSession(sessionName) { StopOnDispose = true };
            session.Source.Dynamic.All += traceEvent =>
            {
                if (Volatile.Read(ref _activeProcessId) != processId ||
                    traceEvent.ProviderGuid != DxgKrnlProvider ||
                    (int)traceEvent.ID != DxgKrnlPresentInfoEventId ||
                    traceEvent.ProcessID != processId)
                {
                    return;
                }

                var timestamp = traceEvent.TimeStamp.Ticks;
                var previous = Interlocked.Exchange(ref _lastPresentTimestamp, timestamp);
                if (previous <= 0 || timestamp <= previous)
                {
                    return;
                }

                var frameTimeMs = (timestamp - previous) / (double)TimeSpan.TicksPerMillisecond;
                if (frameTimeMs is >= 0.1 and <= 1000)
                {
                    _etwSamples.Enqueue(frameTimeMs);
                    while (_etwSamples.Count > MaxSamples)
                    {
                        _etwSamples.TryDequeue(out _);
                    }
                }
            };
            session.EnableProvider(DxgKrnlProvider, TraceEventLevel.Informational, ulong.MaxValue);
            _etwSession = session;
            _ = Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        session.Source.Process();
                    }
                    catch (Exception ex) when (
                        ex is InvalidOperationException or IOException or
                        UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                    {
                        logger.LogWarning(ex, "ETW frame-time event processing stopped.");
                        _etwFailure = ex.Message;
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or
            ArgumentException or System.Security.SecurityException)
        {
            session?.Dispose();
            _etwFailure = ex.Message;
            logger.LogWarning(ex, "Unable to start ETW frame-time capture for process {ProcessId}.", processId);
        }
    }

    private void StopEtwLocked()
    {
        var session = _etwSession;
        _etwSession = null;
        if (session is null)
        {
            return;
        }

        try
        {
            session.Source.StopProcessing();
            session.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            logger.LogWarning(ex, "Unable to stop ETW frame-time capture cleanly.");
        }
    }

    private void ResetSamplesLocked()
    {
        while (_etwSamples.TryDequeue(out _))
        {
        }

        Interlocked.Exchange(ref _lastPresentTimestamp, 0);
    }

    private static FrametimeTelemetry CreateUnavailable(string status, string source, string limitation) =>
        new(null, null, "ms", Array.Empty<double>(), status, false, source, limitation);

    private static FrametimeTelemetry CreateAvailable(IReadOnlyList<double> samples, string source)
    {
        var ordered = samples.Order().ToArray();
        var average = ordered.Average();
        var p95 = ordered[Math.Clamp((int)Math.Ceiling(ordered.Length * .95) - 1, 0, ordered.Length - 1)];
        return new FrametimeTelemetry(
            Math.Round(average, 2),
            Math.Round(p95, 2),
            "ms",
            samples,
            "available",
            true,
            source);
    }

    internal sealed class RtssSharedMemoryReader
    {
        private const int HeaderSize = 36;
        private const int MinV25AppEntrySize = 5032;
        private const int MaxSharedMemorySize = 64 * 1024 * 1024;
        private const int MaxAppCount = 4096;
        private const int FrameTimeBufferSize = 1024;
        private const int ProcessIdOffset = 0;
        private const int Time1Offset = 272;
        private const int FrameTimeBufferOffset = 928;
        private const int FrameTimeBufferPositionOffset = 5024;

        public FrametimeTelemetry Read(int processId)
        {
            if (!OperatingSystem.IsWindows())
            {
                return CreateUnavailable("unavailable", "none", "RTSS está disponível somente no Windows.");
            }

            try
            {
                using var sharedMemory = MemoryMappedFile.OpenExisting(
                    SharedMemoryName,
                    MemoryMappedFileRights.Read);
                using var view = sharedMemory.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                if (view.Capacity < HeaderSize || view.Capacity > MaxSharedMemorySize)
                {
                    return CreateUnavailable("unavailable", "none", "O tamanho da memória compartilhada RTSS não é válido.");
                }

                var data = new byte[(int)view.Capacity];
                if (view.ReadArray(0, data, 0, data.Length) != data.Length)
                {
                    return CreateUnavailable("unavailable", "none", "Não foi possível ler a memória compartilhada RTSS completa.");
                }

                return ParseSnapshot(data, processId, unchecked((uint)Environment.TickCount64));
            }
            catch (FileNotFoundException)
            {
                return CreateUnavailable("unavailable", "none", "RTSS não está em execução.");
            }
            catch (Exception ex) when (
                ex is UnauthorizedAccessException or IOException or
                ArgumentException or System.Security.SecurityException)
            {
                return CreateUnavailable("unavailable", "none", $"Não foi possível ler a memória compartilhada do RTSS: {ex.Message}");
            }
        }

        internal static FrametimeTelemetry ParseSnapshot(byte[] data, int processId, uint now)
        {
            if (data.Length < HeaderSize)
            {
                return CreateUnavailable("unavailable", "none", "O cabeçalho RTSS está incompleto.");
            }

            if (!data.AsSpan(0, 4).SequenceEqual("RTSS"u8))
            {
                return CreateUnavailable("unavailable", "none", "A assinatura da memória compartilhada RTSS é inválida.");
            }

            var version = ReadUInt32(data, 4);
            var entrySize = ReadUInt32(data, 8);
            var entriesOffset = ReadUInt32(data, 12);
            var entryCount = ReadUInt32(data, 16);
            if (version < 0x00020005)
            {
                return CreateUnavailable("unavailable", "none", "RTSS precisa expor a estrutura Shared Memory V2.5 ou posterior.");
            }

            if (entrySize < MinV25AppEntrySize ||
                entryCount > MaxAppCount ||
                entriesOffset < HeaderSize ||
                entriesOffset > data.Length ||
                (long)entryCount * entrySize > data.Length - entriesOffset)
            {
                return CreateUnavailable("unavailable", "none", "Os limites da estrutura RTSS não são válidos.");
            }

            for (var index = 0U; index < entryCount; index++)
            {
                var entryOffset = entriesOffset + (long)index * entrySize;
                if (ReadUInt32(data, checked((int)(entryOffset + ProcessIdOffset))) != (uint)processId)
                {
                    continue;
                }

                var lastFrameTick = ReadUInt32(data, checked((int)(entryOffset + Time1Offset)));
                if (lastFrameTick == 0 || unchecked(now - lastFrameTick) > 5000)
                {
                    return CreateUnavailable("unavailable", "none", "RTSS não possui amostras recentes para este processo.");
                }

                var bufferPosition = ReadUInt32(data, checked((int)(entryOffset + FrameTimeBufferPositionOffset)));
                if (bufferPosition >= FrameTimeBufferSize)
                {
                    return CreateUnavailable("unavailable", "none", "A posição do buffer de frametime RTSS é inválida.");
                }

                var samples = new List<double>(MaxSamples);
                for (var offset = 0; offset < FrameTimeBufferSize && samples.Count < MaxSamples; offset++)
                {
                    var sampleIndex = (int)((bufferPosition - (uint)offset) & (FrameTimeBufferSize - 1));
                    var microseconds = ReadUInt32(
                        data,
                        checked((int)(entryOffset + FrameTimeBufferOffset + sampleIndex * sizeof(uint))));
                    if (microseconds is > 0 and <= 1_000_000)
                    {
                        samples.Add(microseconds / 1000d);
                    }
                }

                samples.Reverse();
                return samples.Count == 0
                    ? CreateUnavailable("unavailable", "none", "RTSS ainda não registrou tempos de quadro para este processo.")
                    : CreateAvailable(samples, "rtss_shared_memory_v2");
            }

            return CreateUnavailable("unavailable", "none", "RTSS não publicou uma entrada de captura para o PID da sessão.");
        }

        private static uint ReadUInt32(byte[] bytes, int offset) =>
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, sizeof(uint)));
    }
}
