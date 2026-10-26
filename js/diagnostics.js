'use strict';

const frametimeLine = document.getElementById('frametimeLine');
const frametimeFigure = document.getElementById('frametimeFigure');
const telemetryState = document.getElementById('telemetryState');
const stutterState = document.getElementById('stutterState');
const stutterCount = document.getElementById('stutterCount');
const stutterP95 = document.getElementById('stutterP95');
const stutterThreshold = document.getElementById('stutterThreshold');
const stutterRootsSummary = document.getElementById('stutterRootsSummary');
const gameModeDiagnosticContext = document.getElementById('gameModeDiagnosticContext');
const hardwareDetailsList = document.getElementById('hardwareDetailsList');
let latestFrametime = null;
let upgradeAssessmentUnavailableDueToBackend = false;
let upgradeAssessmentRequestPending = false;

function formatHardwareBytes(bytes) {
  if (!Number.isFinite(bytes) || bytes <= 0) return window.KOptI18n.translate('Indisponível');
  const unit = bytes >= 1024 ** 3 ? 'GiB' : 'MiB';
  const divisor = unit === 'GiB' ? 1024 ** 3 : 1024 ** 2;
  return `${window.KOptI18n.formatNumber(bytes / divisor, { maximumFractionDigits: 1 })} ${unit}`;
}

function renderUpgradeRecommendations(recommendations) {
  upgradeRecommendationsList.replaceChildren();
  upgradeRecommendationsSection.hidden = recommendations.length === 0;
  if (recommendations.length === 0) {
    return;
  }

  recommendations.forEach((recommendation) => {
    const item = document.createElement('li');
    const title = document.createElement('strong');
    title.textContent = recommendation.category;
    item.append(title);
    [
      `Limitação: ${recommendation.limitation}`,
      `Evidência: ${recommendation.evidence}`,
      `Confiança: ${recommendation.confidence}`,
      `Compatibilidade: ${recommendation.compatibilityStatus}`,
    ].forEach((detail) => {
      item.append(document.createElement('br'), document.createTextNode(detail));
    });
    upgradeRecommendationsList.append(item);
  });
}

function renderHardwareDetails(hardware, unavailableReason = 'Leitura do Windows indisponível') {
  const cpu = hardware?.cpu;
  const memory = hardware?.memory;
  const gpus = Array.isArray(hardware?.gpus)
    ? hardware.gpus
    : hardware?.gpu
      ? [hardware.gpu]
      : [];
  const unavailable = () =>
    `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(unavailableReason)}`;
  const cpuModel = typeof cpu?.model === 'string' &&
    cpu.model.trim() !== '' &&
    cpu.model !== 'Unknown CPU'
    ? cpu.model
    : unavailable();
  const physicalCores = cpu?.physicalCoresStatus === 'available' &&
    Number.isInteger(cpu.physicalCores)
    ? String(cpu.physicalCores)
    : unavailable();
  const logicalCores = Number.isInteger(cpu?.logicalCores) && cpu.logicalCores > 0
    ? String(cpu.logicalCores)
    : unavailable();
  const l3Cache = cpu?.l3CacheStatus === 'available'
    ? formatHardwareBytes(cpu.l3CacheBytes)
    : unavailable();
  const memoryTotal = memory?.totalBytesStatus === 'available' &&
    Number.isFinite(memory.totalBytes) &&
    memory.totalBytes > 0
    ? formatHardwareBytes(memory.totalBytes)
    : unavailable();
  const memoryType = typeof memory?.memoryType === 'string' &&
    memory.memoryType !== 'Unknown'
    ? window.KOptI18n.translate(memory.memoryType)
    : unavailable();
  const identifiedGpus = hardware?.gpuStatus === 'available'
    ? gpus.filter((gpu) => typeof gpu?.model === 'string' && gpu.model.trim() !== '')
    : [];
  const entries = [
    ['Processador', cpuModel],
    ['Núcleos físicos', physicalCores],
    ['Processadores lógicos', logicalCores],
    ['Cache L3', l3Cache],
    ['Memória RAM', memoryTotal],
    ['Tipo de memória', memoryType],
  ];

  if (identifiedGpus.length > 0) {
    identifiedGpus.forEach((gpu) => {
      const vram = gpu.vramStatus === 'available' &&
        Number.isFinite(gpu.vramTotalBytes) &&
        gpu.vramTotalBytes > 0
        ? `${formatHardwareBytes(gpu.vramTotalBytes)} · ${window.KOptI18n.translate(
          gpu.vramSource === 'windows_display_driver_registry'
            ? 'Leitura do driver de vídeo'
            : 'Leitura WMI limitada',
        )}`
        : gpu.vramStatus === 'ambiguous'
          ? window.KOptI18n.translate('VRAM inconclusiva: valores divergentes no Registro')
          : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('VRAM não informada pelo driver')}`;
      entries.push(
        ['Adaptador gráfico', gpu.model],
        ['VRAM', vram],
      );
    });
  } else {
    entries.push(
      ['Adaptador gráfico', unavailable()],
      ['VRAM', unavailable()],
    );
  }

  hardwareDetailsList.replaceChildren();
  entries.forEach(([label, value]) => {
    const term = document.createElement('dt');
    term.textContent = window.KOptI18n.translate(label);
    const description = document.createElement('dd');
    description.textContent = value;
    hardwareDetailsList.append(term, description);
  });
}

function renderUpgradeHardware(hardware) {
  const cpu = hardware.cpu;
  const memory = hardware.memory;
  const gpus = Array.isArray(hardware.gpus)
    ? hardware.gpus
    : hardware.gpu
      ? [hardware.gpu]
      : [];
  const cpuKnown = typeof cpu?.model === 'string' &&
    cpu.model.trim() !== '' &&
    cpu.model !== 'Unknown CPU';
  const memoryKnown = memory?.totalBytesStatus === 'available' &&
    Number.isFinite(memory.totalBytes) &&
    memory.totalBytes > 0;
  const identifiedGpus = hardware.gpuStatus === 'available'
    ? gpus.filter((gpu) => typeof gpu?.model === 'string' && gpu.model.trim() !== '')
    : [];
  const cores = cpu?.physicalCoresStatus === 'available' && Number.isInteger(cpu.physicalCores)
    ? `${cpu.physicalCores} núcleos físicos`
    : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`;
  const logicalCores = Number.isInteger(cpu?.logicalCores) && cpu.logicalCores > 0
    ? `${cpu.logicalCores} processadores lógicos`
    : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`;
  const l3Cache = cpu?.l3CacheStatus === 'available'
    ? formatHardwareBytes(cpu.l3CacheBytes)
    : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`;
  const memoryType = typeof memory?.memoryType === 'string' &&
    memory.memoryType !== 'Unknown'
    ? memory.memoryType
    : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`;
  const gpuModelLines = identifiedGpus.length > 0
    ? identifiedGpus.map((gpu, index) =>
      index === 0
        ? gpu.model
        : `${window.KOptI18n.translate('Identificada:')} ${gpu.model}`)
    : [`${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`];
  const gpuMemoryLines = identifiedGpus.length > 0
    ? identifiedGpus.map((gpu) =>
      gpu.vramStatus === 'available' && Number.isFinite(gpu.vramTotalBytes)
        ? `${formatHardwareBytes(gpu.vramTotalBytes)} · ${window.KOptI18n.translate(
          gpu.vramSource === 'windows_display_driver_registry'
            ? 'Leitura do driver de vídeo'
            : 'Leitura WMI limitada',
        )}`
        : gpu.vramStatus === 'ambiguous'
          ? window.KOptI18n.translate('VRAM inconclusiva: valores divergentes no Registro')
          : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('VRAM não informada pelo driver')}`)
    : [`${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate('Leitura do Windows indisponível')}`];

  detectedCpuModel.textContent = cpuKnown
    ? cpu.model
    : window.KOptI18n.translate('Indisponível');
  detectedCpuDetails.textContent = `${cores} · ${logicalCores}`;
  detectedL3Cache.textContent = l3Cache;
  detectedMemoryTotal.textContent = memoryKnown
    ? formatHardwareBytes(memory.totalBytes)
    : window.KOptI18n.translate('Indisponível');
  detectedMemoryType.textContent = memoryKnown
    ? window.KOptI18n.translate(memoryType)
    : window.KOptI18n.translate('Leitura do Windows indisponível');
  detectedGpuModel.textContent = gpuModelLines.join('\n');
  detectedGpuMemory.textContent = gpuMemoryLines.join('\n');
  detectedGpuSessionStatus.textContent = window.KOptI18n.translate('A GPU usada pelo jogo não foi identificada.');
  hardwareDataSource.textContent = window.KOptI18n.translate('Hardware real · somente leitura');
  renderHardwareDetails(hardware);
}

function setUpgradeAssessmentUnavailable(message, status = 'Avaliação indisponível') {
  upgradeAssessmentUnavailableDueToBackend = status === 'Backend desconectado';
  upgradeAssessmentStatus.textContent = window.KOptI18n.translate(status);
  upgradeAssessmentStatus.classList.remove('is-active');
  upgradeAssessmentSummary.textContent = window.KOptI18n.translate(message);
  renderUpgradeRecommendations([]);
  upgradeAssessmentTime.textContent = '—';
  upgradeAssessmentTime.removeAttribute('datetime');
  hardwareDataSource.textContent = window.KOptI18n.translate(status);

  detectedCpuModel.textContent = window.KOptI18n.translate('Indisponível');
  detectedCpuDetails.textContent = `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(status)}`;
  detectedL3Cache.textContent = `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(status)}`;
  detectedMemoryTotal.textContent = window.KOptI18n.translate('Indisponível');
  detectedMemoryType.textContent = `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(status)}`;
  detectedGpuModel.textContent = window.KOptI18n.translate('Indisponível');
  detectedGpuMemory.textContent = `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(status)}`;
  detectedGpuSessionStatus.textContent = window.KOptI18n.translate(status);
  renderHardwareDetails(null, status);
}

function isUpgradeAssessmentResponse(payload) {
  return payload &&
    typeof payload === 'object' &&
    !Array.isArray(payload) &&
    ['insufficient_evidence', 'rules_not_validated'].includes(payload.status) &&
    typeof payload.summary === 'string' &&
    payload.hardware &&
    typeof payload.hardware === 'object' &&
    Array.isArray(payload.evidence) &&
    payload.evidence.every((item) => typeof item === 'string') &&
    Array.isArray(payload.missingEvidence) &&
    payload.missingEvidence.every((item) => typeof item === 'string') &&
    Array.isArray(payload.recommendations) &&
    payload.recommendations.every((item) =>
      item &&
      typeof item.category === 'string' &&
      typeof item.limitation === 'string' &&
      typeof item.evidence === 'string' &&
      typeof item.confidence === 'string' &&
      typeof item.compatibilityStatus === 'string') &&
    typeof payload.evaluatedAt === 'string' &&
    Number.isFinite(Date.parse(payload.evaluatedAt));
}

async function loadUpgradeAssessment() {
  if (upgradeAssessmentRequestPending) return;
  upgradeAssessmentRequestPending = true;
  refreshUpgradeAssessmentButton.disabled = true;
  if (!window.koptApi?.enabled) {
    setUpgradeAssessmentUnavailable(
      window.KOptI18n.translate('Backend desconectado'),
      'Backend desconectado',
    );
    upgradeAssessmentRequestPending = false;
    return;
  }

  upgradeAssessmentStatus.textContent = window.KOptI18n.translate('Consultando avaliação');
  upgradeAssessmentSummary.textContent = window.KOptI18n.translate(
    'Consultando hardware, telemetria e sessão disponíveis no backend…',
  );
  try {
    const assessment = await window.koptApi.getUpgradeAssessment();
    if (!isUpgradeAssessmentResponse(assessment)) {
      throw new TypeError('A API retornou uma avaliação de upgrades em formato inesperado.');
    }

    renderUpgradeHardware(assessment.hardware);
    renderUpgradeRecommendations(assessment.recommendations);
    upgradeAssessmentSummary.textContent = window.KOptI18n.translate(
      assessment.status === 'insufficient_evidence'
        ? 'Dados insuficientes; nenhuma recomendação validada.'
        : 'Regras de recomendação ainda não validadas.',
    );
    upgradeAssessmentUnavailableDueToBackend = false;
    upgradeAssessmentStatus.textContent = assessment.status === 'insufficient_evidence'
      ? window.KOptI18n.translate('Evidência insuficiente')
      : window.KOptI18n.translate('Regras de recomendação não validadas');
    upgradeAssessmentStatus.classList.remove('is-active');
    const evaluatedAt = new Date(assessment.evaluatedAt);
    upgradeAssessmentTime.dateTime = evaluatedAt.toISOString();
    upgradeAssessmentTime.textContent = evaluatedAt.toLocaleString();
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    const message = describeApiFailure(error);
    const unavailableStatus = error?.code === 'NETWORK_ERROR' ||
      error?.code === 'REQUEST_TIMEOUT'
      ? 'Backend desconectado'
      : 'Avaliação indisponível';
    setBackendTelemetryUnavailable(unavailableStatus);
    setUpgradeAssessmentUnavailable(
      window.KOptI18n.translate(unavailableStatus),
      unavailableStatus,
    );
    reportResult(`Avaliação de upgrades indisponível: ${message}`, true);
  } finally {
    upgradeAssessmentRequestPending = false;
    refreshUpgradeAssessmentButton.disabled = !window.koptApi?.enabled;
  }
}

refreshUpgradeAssessmentButton.addEventListener('click', () => {
  void loadUpgradeAssessment();
});

function formatMetric(value, digits = 1) {
  return Number.isFinite(value)
    ? window.KOptI18n.formatNumber(value, {
      minimumFractionDigits: digits,
      maximumFractionDigits: digits,
    })
    : '—';
}

function setBackendTelemetryText(text, reason = '') {
  ['cpu', 'gpu', 'vram', 'frametime', 'cpuTemp', 'gpuTemp', 'throttling'].forEach((metric) => {
    const valueElement = document.querySelector(`[data-metric="${metric}"]`);
    const reasonElement = document.querySelector(`[data-metric-reason="${metric}"]`);
    valueElement.textContent = window.KOptI18n.translate(text);
    reasonElement.textContent = reason ? window.KOptI18n.translate(reason) : '';
  });
}

function setTelemetryStatus(state, label) {
  telemetryState.dataset.state = state;
  telemetryState.lastChild.textContent = ` ${window.KOptI18n.translate(label)}`;
}

function setBackendTelemetryLoading() {
  frametimeFigure.hidden = true;
  frametimeLine.setAttribute('points', '');
  setBackendTelemetryText('Aguardando amostra', 'Aguardando amostra');
  setTelemetryStatus('warming', 'Aguardando amostra');
  stutterState.textContent = window.KOptI18n.translate('Aguardando amostra');
  stutterCount.textContent = '—';
  stutterP95.textContent = '—';
  stutterThreshold.textContent = '—';
  stutterRootsSummary.textContent = window.KOptI18n.translate('Aguardando eventos de quadros');
}

function setBackendTelemetryUnavailable(reason = 'Backend desconectado') {
  latestFrametime = null;
  frametimeFigure.hidden = true;
  setBackendTelemetryText('Indisponível', reason);
  setTelemetryStatus('unavailable', reason);
  document.getElementById('frametimeCaption').textContent =
    `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(reason)}`;
  frametimeLine.setAttribute('points', '');
  updateStutterSummary(null);
  updateGameModeDiagnostic();
}

function updateMetricDisplays() {
  if (!backendDetectionMode) {
    setBackendTelemetryUnavailable('Backend desconectado');
  }
}

function updateStutterSummary(frametime) {
  const samples = Array.isArray(frametime?.samplesMs)
    ? frametime.samplesMs.filter((sample) => Number.isFinite(sample) && sample > 0).slice(-30)
    : [];
  const p95 = Number.isFinite(frametime?.p95Ms) ? frametime.p95Ms : null;
  stutterP95.textContent = p95 === null ? '—' : `${formatMetric(p95)} ms`;
  stutterThreshold.textContent = '—';
  stutterCount.textContent = `${samples.length} / 30`;
  stutterState.classList.remove('is-warning', 'is-info');

  if (frametime?.status === 'no_active_session') {
    stutterState.textContent = window.KOptI18n.translate('Indisponível');
    stutterCount.textContent = '—';
    stutterP95.textContent = '—';
    stutterRootsSummary.textContent = window.KOptI18n.translate('Inicie uma sessão manual');
    return;
  }

  if (!frametime?.available || samples.length < 30) {
    stutterState.textContent = samples.length > 0
      ? window.KOptI18n.translate('Aguardando amostra')
      : window.KOptI18n.translate('Indisponível');
    stutterRootsSummary.textContent = frametime?.status === 'warming_up'
      ? window.KOptI18n.translate('Aguardando eventos de quadros')
      : frametime?.status === 'unavailable'
        ? window.KOptI18n.translate('RTSS/ETW indisponível ou sem permissão')
        : samples.length > 0
          ? window.KOptI18n.translate('Aguardando amostra')
          : window.KOptI18n.translate('RTSS/ETW indisponível ou sem permissão');
    return;
  }

  const sorted = [...samples].sort((left, right) => left - right);
  const median = (sorted[14] + sorted[15]) / 2;
  const threshold = Math.max(median * 1.5, median + 8);
  const spikes = samples.filter((sample) => sample > threshold).length;
  stutterThreshold.textContent = `${formatMetric(threshold)} ms`;
  stutterState.textContent = spikes === 0 ? 'Sem picos observados' : `${spikes} pico(s) observado(s)`;
  stutterState.classList.add(spikes === 0 ? 'is-info' : 'is-warning');
  stutterRootsSummary.textContent =
    'Variações observadas na amostra; isto não identifica causa nem comprova gargalo.';
}

function updateFrameTimeGraph(frametime) {
  const samples = Array.isArray(frametime?.samplesMs)
    ? frametime.samplesMs.filter((sample) => Number.isFinite(sample) && sample > 0).slice(-30)
    : [];
  const hasChartSamples = frametime?.available === true && samples.length >= 2;
  frametimeFigure.hidden = !hasChartSamples;
  if (!hasChartSamples) {
    frametimeLine.setAttribute('points', '');
    return;
  }
  const min = Math.min(...samples);
  const max = Math.max(...samples);
  const points = samples.map((sample, index) => {
    const x = (index / (samples.length - 1)) * 600;
    const y = 130 - ((sample - min) / Math.max(max - min, 1)) * 110;
    return `${x.toFixed(1)},${y.toFixed(1)}`;
  });
  frametimeLine.setAttribute('points', points.join(' '));
}

function updateGameModeDiagnostic() {
  const title = document.createElement('strong');
  const summary = document.createElement('span');
  if (backendGameSessionActive && activeGame) {
    title.textContent = `Sessão manual: ${activeGame}`;
    summary.textContent = latestFrametime?.available
      ? `Frametime fornecido por ${latestFrametime.source === 'rtss_shared_memory_v2' ? 'RTSS' : 'ETW/PresentMon'}.`
      : latestFrametime?.limitation || 'Aguardando uma fonte real de frametime compatível.';
  } else {
    title.textContent = 'Nenhuma sessão manual ativa';
    summary.textContent = 'O cadastro e a detecção não iniciam ações nem capturas por conta própria.';
  }
  gameModeDiagnosticContext.replaceChildren(title, summary);
}

async function refreshBackendTelemetry() {
  if (!backendDetectionMode) {
    setBackendTelemetryUnavailable('Backend desconectado');
    setUpgradeAssessmentUnavailable(
      window.KOptI18n.translate('Backend desconectado'),
      'Backend desconectado',
    );
    return;
  }
  try {
    const telemetry = await window.koptApi.getTelemetry();
    const cpu = telemetry?.cpu;
    const gpu = telemetry?.gpu;
    latestFrametime = telemetry?.frametime || null;

    const setMetric = (metric, value, reason = '') => {
      document.querySelector(`[data-metric="${metric}"]`).textContent = value;
      document.querySelector(`[data-metric-reason="${metric}"]`).textContent =
        reason ? window.KOptI18n.translate(reason) : '';
    };
    const cpuAvailable = cpu?.usageStatus === 'available' && Number.isFinite(cpu.usagePercent);
    setMetric(
      'cpu',
      cpuAvailable ? `${formatMetric(cpu.usagePercent)}%` : window.KOptI18n.translate('Indisponível'),
      cpuAvailable ? '' : cpu?.usageStatus === 'warming_up'
        ? 'Aguardando amostra'
        : cpu?.usageStatus === 'unsupported'
          ? 'Leitura do Windows indisponível'
          : 'Sem fonte de CPU compatível',
    );
    const gpuAvailable = gpu?.usageStatus === 'available' &&
      Number.isFinite(gpu.usagePercent);
    setMetric(
      'gpu',
      gpuAvailable ? `${formatMetric(gpu.usagePercent)}%` : window.KOptI18n.translate('Indisponível'),
      gpuAvailable
        ? 'Maior uso entre motores gráficos observados.'
        : gpu?.usageStatus === 'warming_up'
          ? 'Aguardando amostra'
          : 'Sem fonte de GPU compatível',
    );
    const vramAvailable = gpu?.vramStatus === 'available' &&
      Number.isFinite(gpu.vramUsedBytes);
    setMetric(
      'vram',
      vramAvailable
        ? `${window.KOptI18n.formatNumber(gpu.vramUsedBytes / 1024 ** 3, { maximumFractionDigits: 1 })} GiB`
        : window.KOptI18n.translate('Indisponível'),
      vramAvailable
        ? 'Soma da VRAM dedicada dos adaptadores.'
        : gpu?.vramStatus === 'warming_up'
          ? 'Aguardando amostra'
          : 'Sem fonte de GPU compatível',
    );
    const frametimeAvailable = latestFrametime?.available === true &&
      Number.isFinite(latestFrametime.averageMs);
    const frametimeReason = latestFrametime?.status === 'no_active_session'
      ? 'Inicie uma sessão manual'
      : latestFrametime?.status === 'warming_up'
        ? 'Aguardando eventos de quadros'
        : 'RTSS/ETW indisponível ou sem permissão';
    setMetric(
      'frametime',
      frametimeAvailable
        ? `${formatMetric(latestFrametime.averageMs)} ms`
        : window.KOptI18n.translate('Indisponível'),
      frametimeAvailable ? '' : frametimeReason,
    );
    const cpuTemperatureAvailable = cpu?.temperatureStatus === 'available' &&
      Number.isFinite(cpu.temperatureCelsius);
    setMetric(
      'cpuTemp',
      cpuTemperatureAvailable
        ? `${formatMetric(cpu.temperatureCelsius)} °C`
        : window.KOptI18n.translate('Indisponível'),
      cpuTemperatureAvailable ? '' : 'Requer driver Ring 0 (fora do escopo atual)',
    );
    const gpuTemperatureAvailable = gpu?.temperatureStatus === 'available' &&
      Number.isFinite(gpu.temperatureCelsius);
    setMetric(
      'gpuTemp',
      gpuTemperatureAvailable
        ? `${formatMetric(gpu.temperatureCelsius)} °C`
        : window.KOptI18n.translate('Indisponível'),
      gpuTemperatureAvailable ? '' : 'Sem fonte de sensor compatível',
    );
    const thermalThrottlingAvailable = gpu?.thermalThrottlingStatus === 'available' &&
      typeof gpu.thermalThrottlingDetected === 'boolean';
    setMetric(
      'throttling',
      thermalThrottlingAvailable
        ? window.KOptI18n.translate(
          gpu.thermalThrottlingDetected ? 'Limitação térmica detectada' : 'Nenhuma limitação térmica reportada',
        )
        : window.KOptI18n.translate('Indisponível'),
      thermalThrottlingAvailable ? '' : 'Sem fonte de throttling compatível',
    );

    const sourceLabel = latestFrametime?.source === 'rtss_shared_memory_v2'
      ? 'RTSS'
      : latestFrametime?.source === 'windows_etw_presentmon' ? 'ETW / PresentMon' : null;
    document.getElementById('frametimeCaption').textContent = latestFrametime?.available
      ? `Frametime · ${sourceLabel || latestFrametime.source}`
      : `${window.KOptI18n.translate('Indisponível')} · ${window.KOptI18n.translate(frametimeReason)}`;
    updateFrameTimeGraph(latestFrametime);
    updateStutterSummary(latestFrametime);

    const hasRealMeasurement = cpu?.usageStatus === 'available' ||
      gpu?.usageStatus === 'available' ||
      gpu?.vramStatus === 'available' ||
      gpu?.temperatureStatus === 'available' ||
      gpu?.thermalThrottlingStatus === 'available' ||
      latestFrametime?.available === true;
    setTelemetryStatus(
      latestFrametime?.available === true ? 'available' : hasRealMeasurement ? 'partial' : 'unavailable',
      latestFrametime?.available === true ? `REAL · ${sourceLabel || 'FRAMETIME'}` : hasRealMeasurement ? 'PARCIAL' : 'Indisponível',
    );
    updateGameModeDiagnostic();
    if (upgradeAssessmentUnavailableDueToBackend) {
      void loadUpgradeAssessment();
    }
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    setBackendTelemetryUnavailable('Backend desconectado');
    setUpgradeAssessmentUnavailable(
      window.KOptI18n.translate('Backend desconectado'),
      'Backend desconectado',
    );
  }
}
