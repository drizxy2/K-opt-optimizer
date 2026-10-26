'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const diagnosticsSource = fs.readFileSync(
  path.join(__dirname, '..', 'js', 'diagnostics.js'),
  'utf8',
);

class TestElement {
  constructor() {
    this.textContent = '';
    this.children = [];
    this.attributes = new Map();
    this.dataset = {};
    this.lastChild = { textContent: '' };
    this.disabled = false;
    this.hidden = true;
    this.classList = {
      add() {},
      remove() {},
      toggle() {},
    };
  }

  addEventListener() {}

  append(...elements) {
    this.children.push(...elements);
    this.textContent += elements.map((element) => element.textContent || '').join('');
  }

  replaceChildren(...elements) {
    this.children = elements;
    this.textContent = elements.map((element) => element.textContent || '').join('');
  }

  setAttribute(name, value) {
    this.attributes.set(name, value);
  }

  removeAttribute(name) {
    this.attributes.delete(name);
  }
}

function createHarness(assessmentResponse, { backendEnabled = true, telemetryResponse = null } = {}) {
  const elements = new Map();
  const selectedElements = new Map();
  const getElement = (id) => {
    if (!elements.has(id)) elements.set(id, new TestElement());
    return elements.get(id);
  };
  const getSelectedElement = (selector) => {
    if (!selectedElements.has(selector)) selectedElements.set(selector, new TestElement());
    return selectedElements.get(selector);
  };
  const resultMessages = [];
  const sharedState = [
    "const detectedCpuModel = document.getElementById('detectedCpuModel');",
    "const detectedCpuDetails = document.getElementById('detectedCpuDetails');",
    "const detectedL3Cache = document.getElementById('detectedL3Cache');",
    "const detectedMemoryTotal = document.getElementById('detectedMemoryTotal');",
    "const detectedMemoryType = document.getElementById('detectedMemoryType');",
    "const detectedGpuModel = document.getElementById('detectedGpuModel');",
    "const detectedGpuMemory = document.getElementById('detectedGpuMemory');",
    "const detectedGpuSessionStatus = document.getElementById('detectedGpuSessionStatus');",
    "const hardwareDataSource = document.getElementById('hardwareDataSource');",
    `const backendDetectionMode = ${backendEnabled};`,
    "const upgradeAssessmentStatus = document.getElementById('upgradeAssessmentStatus');",
    "const upgradeAssessmentSummary = document.getElementById('upgradeAssessmentSummary');",
    "const upgradeRecommendationsSection = document.getElementById('upgradeRecommendationsSection');",
    "const upgradeRecommendationsList = document.getElementById('upgradeRecommendationsList');",
    "const upgradeAssessmentTime = document.getElementById('upgradeAssessmentTime');",
    "const refreshUpgradeAssessmentButton = document.getElementById('refreshUpgradeAssessment');",
    "let processInventory = [];",
    "let processInventoryStatus = 'not_loaded';",
    "let backendGameSessionActive = false;",
    "let activeGame = null;",
  ].join('\n');
  const harness = {
    document: {
      createElement: () => new TestElement(),
      createTextNode: (value) => ({ textContent: value }),
      getElementById: getElement,
      querySelector: getSelectedElement,
    },
    window: {
      KOptI18n: {
        formatNumber: (value) => String(value),
        translate: (value) => value,
      },
      koptApi: {
        enabled: backendEnabled,
        getUpgradeAssessment: async () => assessmentResponse,
        getTelemetry: async () => telemetryResponse,
      },
    },
    describeApiFailure: (error) => error.message,
    reportResult: (message) => resultMessages.push(message),
    reportKoptDiagnosticError: () => {},
    Number,
    Date,
    Array,
    Object,
    TypeError,
    Intl,
    Map,
    Set,
    console,
  };
  vm.runInNewContext(`${sharedState}\n${diagnosticsSource}`, harness, { filename: 'diagnostics.js' });
  return { elements, selectedElements, harness, resultMessages };
}

function createAssessment(overrides = {}) {
  return {
    status: 'insufficient_evidence',
    summary: 'Nenhum upgrade recomendado com os dados atuais.',
    hardware: {
      cpu: {
        model: 'Processador de teste',
        physicalCores: 6,
        physicalCoresStatus: 'available',
        logicalCores: 12,
        l3CacheBytes: 16 * 1024 ** 2,
        l3CacheStatus: 'available',
      },
      memory: {
        totalBytes: 16 * 1024 ** 3,
        totalBytesStatus: 'available',
        memoryType: 'DDR4',
      },
      gpu: {
        model: 'GPU de teste',
        vramTotalBytes: 8 * 1024 ** 3,
        vramStatus: 'available',
        vramSource: 'windows_display_driver_registry',
      },
      gpus: [{
        model: 'GPU de teste',
        vramTotalBytes: 8 * 1024 ** 3,
        vramStatus: 'available',
        vramSource: 'windows_display_driver_registry',
      }],
      gpuStatus: 'available',
    },
    evidence: ['Processador identificado: Processador de teste.'],
    missingEvidence: ['Medições reais de frametime.'],
    recommendations: [],
    evaluatedAt: '2026-10-09T12:00:00Z',
    ...overrides,
  };
}

test('renders a real assessment and keeps hardware values from the API', async () => {
  const { elements, harness } = createHarness(createAssessment());

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('upgradeAssessmentStatus').textContent, 'Evidência insuficiente');
  assert.equal(elements.get('upgradeAssessmentSummary').textContent, 'Dados insuficientes; nenhuma recomendação validada.');
  assert.equal(elements.get('detectedCpuModel').textContent, 'Processador de teste');
  assert.equal(elements.get('detectedMemoryTotal').textContent, '16 GiB');
  assert.equal(elements.get('detectedGpuModel').textContent, 'GPU de teste');
  assert.equal(elements.get('detectedGpuMemory').textContent, '8 GiB · Leitura do driver de vídeo');
  assert.equal(elements.get('detectedGpuSessionStatus').textContent, 'A GPU usada pelo jogo não foi identificada.');
  assert.equal(elements.get('hardwareDataSource').textContent, 'Hardware real · somente leitura');
  assert.equal(elements.get('upgradeRecommendationsSection').hidden, true);
  assert.deepEqual(elements.get('upgradeRecommendationsList').children, []);
  assert.equal(elements.get('upgradeAssessmentTime').dateTime, '2026-10-09T12:00:00.000Z');
  assert.equal(elements.get('refreshUpgradeAssessment').disabled, false);
});

test('renders detailed hardware inside the computer hardware card with formatted units', async () => {
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  const hardwareCard = html.slice(
    html.indexOf('<section class="card hardware-card"'),
    html.indexOf('</section>', html.indexOf('<section class="card hardware-card"')),
  );
  assert.match(hardwareCard, /<details class="tweak-more hardware-details">[\s\S]*<summary>Ver detalhes<\/summary>[\s\S]*id="hardwareDetailsList"/);

  const assessment = createAssessment();
  assessment.hardware.gpus = [
    {
      model: 'GPU dedicada de teste',
      vramTotalBytes: 8 * 1024 ** 3,
      vramStatus: 'available',
      vramSource: 'windows_display_driver_registry',
    },
    {
      model: 'GPU integrada de teste',
      vramTotalBytes: 512 * 1024 ** 2,
      vramStatus: 'available',
      vramSource: 'windows_display_driver_registry',
    },
  ];
  const { elements, harness } = createHarness(assessment);

  await harness.loadUpgradeAssessment();

  const details = elements.get('hardwareDetailsList').children;
  const rows = new Map();
  for (let index = 0; index < details.length; index += 2) {
    const label = details[index].textContent;
    const value = details[index + 1].textContent;
    const values = rows.get(label) || [];
    values.push(value);
    rows.set(label, values);
  }

  assert.deepEqual(rows.get('Processador'), ['Processador de teste']);
  assert.deepEqual(rows.get('Núcleos físicos'), ['6']);
  assert.deepEqual(rows.get('Processadores lógicos'), ['12']);
  assert.deepEqual(rows.get('Cache L3'), ['16 MiB']);
  assert.deepEqual(rows.get('Memória RAM'), ['16 GiB']);
  assert.deepEqual(rows.get('Tipo de memória'), ['DDR4']);
  assert.deepEqual(rows.get('Adaptador gráfico'), ['GPU dedicada de teste', 'GPU integrada de teste']);
  assert.deepEqual(rows.get('VRAM'), ['8 GiB · Leitura do driver de vídeo', '512 MiB · Leitura do driver de vídeo']);
  assert.doesNotMatch(details.map((item) => item.textContent).join(' '), /\b(?:bytes|[0-9]{7,})\b/i);
});

test('shows unavailable hardware details without retaining stale values', async () => {
  const { elements, harness } = createHarness(createAssessment());
  await harness.loadUpgradeAssessment();
  harness.window.koptApi.getUpgradeAssessment = async () => {
    throw new Error('Backend offline');
  };

  await harness.loadUpgradeAssessment();

  const details = elements.get('hardwareDetailsList').children;
  assert.equal(details[1].textContent, 'Indisponível · Avaliação indisponível');
  const adapterIndex = details.findIndex((item) => item.textContent === 'Adaptador gráfico');
  assert.equal(details[adapterIndex + 1].textContent, 'Indisponível · Avaliação indisponível');
  assert.doesNotMatch(details.map((item) => item.textContent).join(' '), /Processador de teste|16 GiB|GPU de teste/);
});

test('shows integrated and discrete adapters without claiming which one the game uses', async () => {
  const assessment = createAssessment();
  assessment.hardware.gpus = [
    {
      model: 'GPU dedicada de teste',
      vramTotalBytes: 8 * 1024 ** 3,
      vramStatus: 'available',
      vramSource: 'windows_display_driver_registry',
    },
    {
      model: 'GPU integrada de teste',
      vramTotalBytes: null,
      vramStatus: 'unavailable',
      vramSource: 'unavailable',
    },
  ];
  const { elements, harness } = createHarness(assessment);

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('detectedGpuModel').textContent, 'GPU dedicada de teste\nIdentificada: GPU integrada de teste');
  assert.equal(elements.get('detectedGpuMemory').textContent, '8 GiB · Leitura do driver de vídeo\nIndisponível · VRAM não informada pelo driver');
  assert.equal(elements.get('detectedGpuSessionStatus').textContent, 'A GPU usada pelo jogo não foi identificada.');
  assert.equal(elements.get('detectedGpuMemory').textContent, '8 GiB · Leitura do driver de vídeo\nIndisponível · VRAM não informada pelo driver');
});

test('shows unavailable hardware with a reason and does not infer missing values', async () => {
  const assessment = createAssessment({
    hardware: {
      cpu: {
        model: 'Unknown CPU',
        physicalCores: null,
        physicalCoresStatus: 'unavailable',
        logicalCores: 0,
        l3CacheBytes: null,
        l3CacheStatus: 'unavailable',
      },
      memory: {
        totalBytes: null,
        totalBytesStatus: 'unavailable',
        memoryType: 'Unknown',
      },
      gpu: null,
      gpus: [],
      gpuStatus: 'unavailable',
    },
  });
  const { elements, harness } = createHarness(assessment);

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('detectedCpuModel').textContent, 'Indisponível');
  assert.match(elements.get('detectedCpuDetails').textContent, /Indisponível · Leitura do Windows indisponível/);
  assert.equal(elements.get('detectedMemoryTotal').textContent, 'Indisponível');
  assert.equal(elements.get('detectedMemoryType').textContent, 'Leitura do Windows indisponível');
  assert.equal(elements.get('detectedGpuModel').textContent, 'Indisponível · Leitura do Windows indisponível');
  assert.match(elements.get('detectedGpuMemory').textContent, /Indisponível · Leitura do Windows indisponível/);
  assert.equal(elements.get('upgradeRecommendationsSection').hidden, true);
  assert.deepEqual(elements.get('upgradeRecommendationsList').children, []);
});

test('displays API failures explicitly and clears stale hardware values', async () => {
  const { elements, harness, resultMessages } = createHarness({
    status: 'insufficient_evidence',
    summary: 'Malformed response',
    hardware: {},
    evidence: [],
    missingEvidence: [],
    recommendations: [],
    evaluatedAt: 'invalid-date',
  });

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('upgradeAssessmentSummary').textContent, 'Avaliação indisponível');
  assert.equal(elements.get('detectedCpuModel').textContent, 'Indisponível');
  assert.equal(elements.get('upgradeAssessmentTime').textContent, '—');
  assert.equal(resultMessages.length, 1);
  assert.equal(elements.get('refreshUpgradeAssessment').disabled, false);
});

test('does not call the API when backend integration is disabled', async () => {
  const { elements, harness } = createHarness(createAssessment());
  let requests = 0;
  harness.window.koptApi.enabled = false;
  harness.window.koptApi.getUpgradeAssessment = async () => {
    requests += 1;
    return createAssessment();
  };

  await harness.loadUpgradeAssessment();

  assert.equal(requests, 0);
  assert.equal(elements.get('upgradeAssessmentStatus').textContent, 'Backend desconectado');
  assert.equal(elements.get('refreshUpgradeAssessment').disabled, true);
});

test('renders an API request error instead of leaving the card in a loading state', async () => {
  const { elements, harness, resultMessages } = createHarness(createAssessment());
  harness.window.koptApi.getUpgradeAssessment = async () => {
    throw new Error('Backend offline');
  };

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('upgradeAssessmentSummary').textContent, 'Avaliação indisponível');
  assert.equal(elements.get('upgradeAssessmentStatus').textContent, 'Avaliação indisponível');
  assert.match(resultMessages[0], /Backend offline/);
});

test('shows the suggestions section only when the API returns recommendations', async () => {
  const recommendation = {
    category: 'GPU',
    limitation: 'Uso elevado durante a captura',
    evidence: 'Uso real sustentado',
    confidence: 'média',
    compatibilityStatus: 'precisa confirmar',
  };
  const { elements, harness } = createHarness(createAssessment({
    recommendations: [recommendation],
  }));

  await harness.loadUpgradeAssessment();

  assert.equal(elements.get('upgradeRecommendationsSection').hidden, false);
  assert.match(elements.get('upgradeRecommendationsList').children[0].textContent, /GPU/);
});

test('keeps only the requested three evidence requirements in the upgrade view', () => {
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  const panelStart = html.indexOf('<section class="card upgrade-assessment-card"');
  const panelEnd = html.indexOf('</section>', html.indexOf('id="upgradeAssessmentTime"', panelStart));
  const assessmentPanel = panelStart >= 0 && panelEnd >= 0
    ? html.slice(panelStart, panelEnd + '</section>'.length)
    : '';

  assert.ok(assessmentPanel);
  assert.match(assessmentPanel, /Uso de CPU, GPU e VRAM \(total e por núcleo\)/);
  assert.match(assessmentPanel, /Qual GPU o jogo está usando/);
  assert.match(assessmentPanel, /Frametime médio e P95, em mais de uma captura/);
  assert.doesNotMatch(assessmentPanel, /Hardware identificado|Evidências disponíveis/);
  assert.doesNotMatch(assessmentPanel, /upgradeEvidenceList|upgradeHardwareEvidence/);
  assert.match(assessmentPanel, /class="upgrade-evidence-intro">Para recomendar um upgrade, falta medir durante uma sessão de jogo:<\/p>/);
  const css = fs.readFileSync(path.join(__dirname, '..', 'style.css'), 'utf8');
  assert.match(css, /\.upgrade-assessment-grid \.upgrade-evidence-intro\s*\{[^}]*font-size:\s*10px;/s);
});

test('renders available telemetry only from the backend response', async () => {
  const telemetry = {
    cpu: { usageStatus: 'available', usagePercent: 18.4, temperatureStatus: 'unavailable' },
    gpu: {
      status: 'available',
      usagePercent: null,
      vramUsedBytes: null,
      temperatureCelsius: 67,
      temperatureStatus: 'available',
      thermalThrottlingDetected: true,
      thermalThrottlingStatus: 'available',
    },
    frametime: {
      available: true,
      averageMs: 8.5,
      p95Ms: 12.1,
      samplesMs: [8.2, 8.5, 8.8],
      status: 'available',
      source: 'rtss_shared_memory_v2',
    },
  };
  const { elements, selectedElements, harness } = createHarness(createAssessment(), {
    backendEnabled: true,
    telemetryResponse: telemetry,
  });

  await harness.refreshBackendTelemetry();

  assert.equal(selectedElements.get('[data-metric="cpu"]').textContent, '18.4%');
  assert.equal(selectedElements.get('[data-metric-reason="cpu"]').textContent, '');
  assert.equal(selectedElements.get('[data-metric="frametime"]').textContent, '8.5 ms');
  assert.equal(selectedElements.get('[data-metric-reason="frametime"]').textContent, '');
  assert.equal(elements.get('frametimeFigure').hidden, false);
  assert.notEqual(elements.get('frametimeLine').attributes.get('points'), '');
  assert.equal(selectedElements.get('[data-metric="gpu"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="gpu"]').textContent, 'Sem fonte de GPU compatível');
  assert.equal(selectedElements.get('[data-metric="gpuTemp"]').textContent, '67 °C');
  assert.equal(selectedElements.get('[data-metric-reason="gpuTemp"]').textContent, '');
  assert.equal(selectedElements.get('[data-metric="throttling"]').textContent, 'Limitação térmica detectada');
  assert.equal(selectedElements.get('[data-metric-reason="throttling"]').textContent, '');
});

test('shows unavailable telemetry with a short reason and no fabricated values', async () => {
  const { elements, selectedElements, harness } = createHarness(createAssessment(), {
    backendEnabled: true,
    telemetryResponse: {
      cpu: { usageStatus: 'warming_up', usagePercent: null, temperatureStatus: 'unavailable' },
      gpu: { status: 'unavailable', usagePercent: null, vramUsedBytes: null },
      frametime: {
        available: false,
        averageMs: null,
        p95Ms: null,
        samplesMs: [],
        status: 'no_active_session',
        source: 'none',
      },
    },
  });

  await harness.refreshBackendTelemetry();

  assert.equal(selectedElements.get('[data-metric="cpu"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="cpu"]').textContent, 'Aguardando amostra');
  assert.equal(selectedElements.get('[data-metric="gpuTemp"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="gpuTemp"]').textContent, 'Sem fonte de sensor compatível');
  assert.equal(selectedElements.get('[data-metric="cpuTemp"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="cpuTemp"]').textContent, 'Requer driver Ring 0 (fora do escopo atual)');
  assert.equal(elements.get('frametimeFigure').hidden, true);
  assert.equal(elements.get('frametimeLine').attributes.get('points'), '');
  assert.equal(selectedElements.get('[data-metric="throttling"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="throttling"]').textContent, 'Sem fonte de throttling compatível');
  assert.equal(selectedElements.get('[data-metric="frametime"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="frametime"]').textContent, 'Inicie uma sessão manual');
});

test('clears stale hardware and telemetry values when the backend is disconnected', async () => {
  const { elements, selectedElements, harness } = createHarness(createAssessment(), {
    backendEnabled: false,
  });
  elements.get('detectedCpuModel').textContent = 'Valor antigo';
  selectedElements.set('[data-metric="cpu"]', new TestElement());
  selectedElements.get('[data-metric="cpu"]').textContent = '99%';
  selectedElements.set('[data-metric-reason="cpu"]', new TestElement());
  selectedElements.get('[data-metric-reason="cpu"]').textContent = 'valor antigo';
  selectedElements.set('[data-metric="gpuTemp"]', new TestElement());
  selectedElements.get('[data-metric="gpuTemp"]').textContent = '82 °C';
  selectedElements.set('[data-metric-reason="gpuTemp"]', new TestElement());
  selectedElements.get('[data-metric-reason="gpuTemp"]').textContent = 'valor antigo';
  selectedElements.set('[data-metric="throttling"]', new TestElement());
  selectedElements.get('[data-metric="throttling"]').textContent = 'detectado';

  await harness.refreshBackendTelemetry();

  assert.equal(elements.get('detectedCpuModel').textContent, 'Indisponível');
  assert.equal(elements.get('hardwareDataSource').textContent, 'Backend desconectado');
  assert.equal(elements.get('upgradeRecommendationsSection').hidden, true);
  assert.deepEqual(elements.get('upgradeRecommendationsList').children, []);
  assert.equal(selectedElements.get('[data-metric="cpu"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="cpu"]').textContent, 'Backend desconectado');
  assert.equal(selectedElements.get('[data-metric="frametime"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric="gpuTemp"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="gpuTemp"]').textContent, 'Backend desconectado');
  assert.equal(selectedElements.get('[data-metric="throttling"]').textContent, 'Indisponível');
  assert.equal(selectedElements.get('[data-metric-reason="throttling"]').textContent, 'Backend desconectado');
  assert.equal(elements.get('frametimeFigure').hidden, true);
  assert.equal(elements.get('frametimeLine').attributes.get('points'), '');
});
