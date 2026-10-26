'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '..', 'js', 'tweaks.js'), 'utf8');
const indexSource = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
const styleSource = fs.readFileSync(path.join(__dirname, '..', 'style.css'), 'utf8');
const translateStart = source.indexOf('function translateUiText(source) {');
const translateEnd = source.indexOf('\n}', translateStart) + 2;
const renderStart = source.indexOf('function renderTweaks() {');
const renderEnd = source.indexOf('refreshHagsStateButton.addEventListener', renderStart);
const changedStart = source.indexOf('function getChangedTweaks() {');
const updateStart = source.indexOf('function updateApplyButton() {', changedStart);
const updateEnd = source.indexOf('tweakCheckboxes.forEach((checkbox) => checkbox.addEventListener', updateStart);
const commitStart = source.indexOf('async function commitTweaks(changes) {');
const commitEnd = source.indexOf('applyTweaksButton.addEventListener(\'click\'', commitStart);
assert.ok(renderStart >= 0 && renderEnd > renderStart, 'renderTweaks function exists');
assert.ok(translateStart >= 0 && translateEnd > translateStart, 'translateUiText function exists');
assert.ok(changedStart >= 0 && updateStart > changedStart, 'getChangedTweaks function exists');
assert.ok(updateStart >= 0 && updateEnd > updateStart, 'updateApplyButton function exists');
assert.ok(commitStart >= 0 && commitEnd > commitStart, 'commitTweaks function exists');

class TestElement {
  constructor(id = '') {
    this.id = id;
    this.dataset = {};
    this.value = '';
    this.textContent = '';
    this.title = '';
    this.checked = false;
    this.indeterminate = false;
    this.disabled = false;
    this.children = [];
    this.listenerCounts = new Map();
    this.listeners = new Map();
    this.classList = {
      toggle() {},
      add() {},
      remove() {},
    };
  }

  replaceChildren() {
    this.children = [];
    this.value = '';
  }

  append(...children) {
    this.children.push(...children);
    if (!this.value) this.value = children.find((child) => child.value)?.value || '';
  }

  querySelector(selector) {
    if (selector !== 'option[selected]') return null;
    return this.options?.find((option) => option.selected) || null;
  }

  addEventListener(type, listener) {
    this.listenerCounts.set(type, (this.listenerCounts.get(type) || 0) + 1);
    this.listeners.set(type, listener);
  }

  setAttribute() {}
}

function createHarness(statuses, ids = ['windows-game-mode', 'high-performance-power-plan', 'hags']) {
  const elements = new Map();
  const valueSelects = new Map();
  const stateLabels = new Map();
  const apiCalls = [];
  const reportMessages = [];
  const checkboxes = ids.map((id) => {
    const checkbox = new TestElement();
    checkbox.dataset.tweakId = id;
    return checkbox;
  });
  const prioritySeparationValue = new TestElement('win32PrioritySeparationValue');
  elements.set('win32PrioritySeparationValue', prioritySeparationValue);
  if (ids.includes('system-responsiveness')) {
    const valueSelect = new TestElement('systemResponsivenessValue');
    valueSelect.options = [
      { value: '0' },
      { value: '10' },
      { value: '20', selected: true },
    ];
    valueSelect.value = '20';
    valueSelects.set('system-responsiveness', valueSelect);
  }
  const context = {
    tweakCheckboxes: checkboxes,
    tweakNames: { 'win32-priority-separation': 'Escalonamento de CPU do Windows' },
    windowsTweakStatuses: new Map(statuses.map((status) => [status.id, status])),
    tweakStatusLoadStarted: true,
    preferences: { tweaks: {}, games: [], gameExecutablePaths: {} },
    observedStateLabels: {
      enabled: {},
      disabled: {},
      system_default: {},
      inferred_disabled: {},
      unavailable: {},
      unsupported: {},
      unknown: {},
      not_applicable: {},
      pending_validation: {},
    },
    refreshHagsStateButton: new TestElement(),
    prioritySeparationValue,
    addGameExecutableButton: new TestElement(),
    gameExecutablePathError: new TestElement(),
    gameExecutableList: new TestElement(),
    gameExecutableTweakDefinitions: [
      { id: 'high-performance-gpu', title: 'GPU', description: 'GPU only', label: 'GPU for selected game' },
      { id: 'disable-fullscreen-optimizations', title: 'Fullscreen', description: 'Fullscreen only', label: 'Fullscreen for selected game' },
    ],
    gameExecutableStatusRequests: new Map(),
    gameExecutableTweakRequestPending: new Set(),
    pendingGameExecutablePickers: new Map(),
    MAX_TRACKED_ENTRIES: 10000,
    applyTweaksButton: new TestElement(),
    gameExecutableTweakStatuses: new Map(),
    reportResult: (...args) => reportMessages.push(args),
    reportKoptDiagnosticError: () => {},
    describeApiFailure: (error) => String(error),
    refreshWindowsTweakStatuses: async () => {},
    window: {
      KOptI18n: { translate: (text) => text },
      koptApi: {
        enabled: true,
        applyTweak: async (...args) => {
          apiCalls.push(args);
          return { success: true, enabled: args[1].enabled };
        },
      },
    },
    document: {
      activeElement: null,
      createElement: () => new TestElement(),
      getElementById: (id) => {
        if (!elements.has(id)) elements.set(id, new TestElement(id));
        return elements.get(id);
      },
      querySelector: (selector) => {
        const match = selector.match(/\[data-(state|observed-state)-for="([^"]+)"\]/);
        const valueMatch = selector.match(/\[data-value-for="([^"]+)"\]/);
        if (match) {
          if (!stateLabels.has(match[2])) stateLabels.set(match[2], new TestElement(match[2]));
          return stateLabels.get(match[2]);
        }
        return valueMatch ? valueSelects.get(valueMatch[1]) || null : null;
      },
    },
  };
  vm.createContext(context);
  vm.runInContext(
    `${source.slice(translateStart, translateEnd).trim()}\n${source.slice(renderStart, renderEnd).trim()}\n${source.slice(changedStart, updateStart).trim()}\n${source.slice(updateStart, updateEnd).trim()}\n${source.slice(commitStart, commitEnd).trim()}`,
    context,
  );
  context.renderTweaks();
  return { checkboxes, context, apiCalls, reportMessages, stateLabels };
}

function makeStatus(id, observedState, enabled = false) {
  return {
    id,
    enabled,
    available: true,
    originalSnapshotAvailable: true,
    observedState,
    limitation: null,
  };
}

test('keeps unset game-mode and HAGS values neutral instead of claiming a detected off state', () => {
  const { checkboxes } = createHarness([
    makeStatus('windows-game-mode', 'system_default'),
    makeStatus('high-performance-power-plan', 'disabled'),
    makeStatus('hags', 'inferred_disabled'),
  ]);

  assert.equal(checkboxes[0].indeterminate, true);
  assert.equal(checkboxes[0].checked, false);
  assert.equal(checkboxes[2].indeterminate, true);
  assert.equal(checkboxes[2].checked, false);
  assert.equal(checkboxes[2].disabled, false);
});

test('allows changing externally enabled game mode and HAGS', () => {
  const { checkboxes, context } = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
    makeStatus('high-performance-power-plan', 'disabled'),
    makeStatus('hags', 'enabled', true),
  ]);

  assert.equal(checkboxes[0].checked, true);
  assert.equal(checkboxes[0].disabled, false);
  assert.equal(checkboxes[2].checked, true);
  assert.equal(checkboxes[2].disabled, false);
  assert.equal(context.getChangedTweaks().length, 0);

  checkboxes[2].checked = false;
  assert.equal(context.getChangedTweaks().length, 1);
  assert.equal(context.getChangedTweaks()[0].dataset.tweakId, 'hags');
});

test('blocks restoring externally paused DiagTrack when no original snapshot exists', () => {
  const { checkboxes } = createHarness([
    {
      ...makeStatus('telemetry-service-pause', 'enabled', true),
      rollbackBackupAvailable: false,
    },
  ], ['telemetry-service-pause']);

  assert.equal(checkboxes[0].checked, true);
  assert.equal(checkboxes[0].disabled, true);
});

test('keeps the specified advanced registry catalog blocked pending individual validation', () => {
  const { checkboxes } = createHarness([{
    ...makeStatus('advanced-registry-tuning', 'pending_validation'),
    available: false,
  }], ['advanced-registry-tuning']);

  assert.equal(checkboxes[0].disabled, true);
  assert.equal(checkboxes[0].checked, false);
});

test('renders each implemented global registry tweak as an individual control', () => {
  const ids = [
    'network-throttling-index',
    'system-responsiveness',
    'mmcss-games-gpu-priority',
    'mmcss-games-priority',
    'disable-paging-executive',
    'power-throttling-off',
    'ntfs-disable-last-access-update',
    'ntfs-disable-8dot3-name-creation',
    'mouse-data-queue-size',
    'core-parking-visibility',
    'delivery-optimization-download-mode',
  ];

  ids.forEach((id) => {
    assert.match(indexSource, new RegExp(`class="tweak-checkbox" data-tweak-id="${id}"`));
    assert.match(indexSource, new RegExp(`data-state-for="${id}"`));
    assert.match(indexSource, new RegExp(`data-observed-state-for="${id}"`));
  });
});

test('reflects an observed Win32PrioritySeparation value or defaults to 0x26', () => {
  const { checkboxes: detectedCheckboxes, context: detectedContext } = createHarness([
    makeStatus('win32-priority-separation', 'enabled', true),
  ], ['win32-priority-separation']);
  detectedContext.windowsTweakStatuses.get('win32-priority-separation').configuredValue = 42;

  detectedContext.renderTweaks();
  assert.equal(detectedCheckboxes[0].checked, true);
  assert.equal(detectedContext.prioritySeparationValue.value, '42');
  detectedContext.prioritySeparationValue.value = '38';
  assert.equal(detectedContext.getChangedTweaks()[0], detectedCheckboxes[0]);

  const { context: defaultContext } = createHarness([
    makeStatus('win32-priority-separation', 'system_default', false),
  ], ['win32-priority-separation']);
  defaultContext.renderTweaks();
  assert.equal(defaultContext.prioritySeparationValue.value, '38');
});

test('reflects and submits the selected SystemResponsiveness value', async () => {
  const { checkboxes, context, apiCalls } = createHarness([
    { ...makeStatus('system-responsiveness', 'enabled', true), configuredValue: 10 },
  ], ['system-responsiveness']);
  const valueSelect = context.document.querySelector('[data-value-for="system-responsiveness"]');

  assert.equal(valueSelect.value, '10');
  valueSelect.value = '0';
  assert.equal(context.getChangedTweaks()[0], checkboxes[0]);

  await context.commitTweaks(checkboxes);

  assert.equal(apiCalls.length, 1);
  assert.equal(apiCalls[0][0], 'system-responsiveness');
  assert.equal(apiCalls[0][1].value, 0);
});

test('sends the selected Win32PrioritySeparation value when committing the tweak', async () => {
  const { checkboxes, context, apiCalls } = createHarness([
    { ...makeStatus('win32-priority-separation', 'enabled', true), configuredValue: 0x26 },
  ], ['win32-priority-separation']);
  context.prioritySeparationValue.value = '42';

  await context.commitTweaks(checkboxes);

  assert.equal(apiCalls.length, 1);
  assert.equal(apiCalls[0][0], 'win32-priority-separation');
  assert.deepEqual({ ...apiCalls[0][1] }, {
    enabled: true,
    informedConfirmation: true,
    rollbackBackupAcknowledged: true,
    value: 0x2A,
  });
});

test('allows multiple pending tweaks while keeping the main screen free of repeated backup instructions', () => {
  const { checkboxes, context } = createHarness([
    makeStatus('windows-game-mode', 'disabled'),
    makeStatus('high-performance-power-plan', 'disabled'),
  ], ['windows-game-mode', 'high-performance-power-plan']);

  checkboxes[0].checked = true;
  checkboxes[1].checked = true;
  context.updateApplyButton();

  assert.equal(context.applyTweaksButton.disabled, false);

  checkboxes[1].checked = false;
  context.updateApplyButton();

  assert.equal(context.applyTweaksButton.disabled, false);
});

test('shows numeric summaries and counts unknown Windows states without claiming they are disabled', () => {
  const { context } = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
    makeStatus('high-performance-power-plan', 'system_default'),
    makeStatus('hags', 'inferred_disabled'),
  ]);

  assert.equal(
    context.document.getElementById('safeTweaksSummary').textContent,
    '1 ativo · 0 inativos · 1 sem confirmação',
  );
  assert.equal(
    context.document.getElementById('rebootTweaksSummary').textContent,
    '0 ativos · 0 inativos · 1 sem confirmação',
  );
});

test('uses plural labels and omits the unconfirmed count when all states are known', () => {
  const { context } = createHarness([
    makeStatus('windows-game-mode', 'disabled'),
    makeStatus('high-performance-power-plan', 'disabled'),
    makeStatus('hags', 'enabled', true),
  ]);

  assert.equal(
    context.document.getElementById('safeTweaksSummary').textContent,
    '0 ativos · 2 inativos',
  );
  assert.equal(
    context.document.getElementById('rebootTweaksSummary').textContent,
    '1 ativo · 0 inativos',
  );
});

test('pluralizes tweak status counts and shows unconfirmed states only when the count is positive', () => {
  const mixed = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
    makeStatus('high-performance-power-plan', 'disabled'),
    makeStatus('hags', 'enabled', true),
  ]).context;
  assert.equal(
    mixed.document.getElementById('safeTweaksSummary').textContent,
    '1 ativo · 1 inativo',
  );
  assert.equal(
    mixed.document.getElementById('rebootTweaksSummary').textContent,
    '1 ativo · 0 inativos',
  );
  assert.doesNotMatch(mixed.document.getElementById('safeTweaksSummary').textContent, /sem confirmação/);

  const active = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
    makeStatus('high-performance-power-plan', 'enabled', true),
    makeStatus('hags', 'disabled'),
  ]).context;
  assert.equal(
    active.document.getElementById('safeTweaksSummary').textContent,
    '2 ativos · 0 inativos',
  );
  assert.equal(
    active.document.getElementById('rebootTweaksSummary').textContent,
    '0 ativos · 1 inativo',
  );

  const unconfirmed = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
    makeStatus('hags', 'disabled'),
  ]).context;
  assert.equal(
    unconfirmed.document.getElementById('safeTweaksSummary').textContent,
    '1 ativo · 0 inativos · 1 sem confirmação',
  );
});

test('marks turning off an active tweak as restoring its original value', () => {
  const { checkboxes, context, stateLabels } = createHarness([
    makeStatus('windows-game-mode', 'enabled', true),
  ], ['windows-game-mode']);

  checkboxes[0].checked = false;
  context.updateApplyButton();

  assert.equal(stateLabels.get('windows-game-mode').textContent, 'Pendente · restaurar valor original');
  assert.equal(context.applyTweaksButton.disabled, false);
});

test('applies selected tweaks sequentially and continues after a partial failure', async () => {
  const { checkboxes, context, apiCalls, reportMessages } = createHarness([
    makeStatus('windows-game-mode', 'disabled'),
    makeStatus('high-performance-power-plan', 'disabled'),
  ], ['windows-game-mode', 'high-performance-power-plan']);
  checkboxes.forEach((checkbox) => { checkbox.checked = true; });
  const events = [];
  context.window.koptApi.applyTweak = async (...args) => {
    apiCalls.push(args);
    const id = args[0];
    events.push(`start:${id}`);
    await Promise.resolve();
    events.push(`end:${id}`);
    return id === 'windows-game-mode'
      ? { success: true, enabled: true }
      : { success: false, message: 'Falha simulada' };
  };

  await context.commitTweaks(checkboxes);

  assert.deepEqual(events, [
    'start:windows-game-mode',
    'end:windows-game-mode',
    'start:high-performance-power-plan',
    'end:high-performance-power-plan',
  ]);
  assert.equal(apiCalls.length, 2);
  assert.match(reportMessages.at(-1)[0], /1 ajuste\(s\) confirmado\(s\); 1 falha\(s\)/);
  assert.match(reportMessages.at(-1)[0], /Falha simulada/);
  assert.equal(reportMessages.at(-1)[1], true);
});

test('uses the right column for experimental tweak groups on wide screens and collapses on narrow screens', () => {
  assert.match(styleSource, /\.experimental-tweaks\s*\{[^}]*grid-template-columns:\s*repeat\(2,\s*minmax\(0,\s*1fr\)\)/s);
  assert.match(styleSource, /@media\s*\(max-width:\s*760px\)\s*\{[\s\S]*?\.experimental-tweaks\s*\{[^}]*grid-template-columns:\s*1fr/s);
});

test('spreads advanced tweaks across the unused desktop column and stacks them on mobile', () => {
  assert.match(indexSource, /<section class="card advanced-tweaks-card">[\s\S]*?PREFERÊNCIAS AVANÇADAS/);
  assert.match(styleSource, /\.advanced-tweaks-card\s*\{[^}]*grid-column:\s*1\s*\/\s*-1/s);
  assert.match(styleSource, /\.advanced-tweaks-card\s*>\s*\.tweak-list\s*\{[^}]*grid-template-columns:\s*repeat\(2,\s*minmax\(0,\s*1fr\)\)/s);
  assert.match(styleSource, /@media\s*\(max-width:\s*760px\)\s*\{[\s\S]*?\.advanced-tweaks-card\s*>\s*\.tweak-list\s*\{[^}]*grid-template-columns:\s*1fr/s);
});

test('uses one dismissible backup notice and hides long tweak descriptions behind details', () => {
  const performancePanel = indexSource.slice(
    indexSource.indexOf('id="panel-performance"'),
    indexSource.indexOf('id="panel-tweaks"'),
  );
  const tweakPanel = indexSource.slice(indexSource.indexOf('id="panel-tweaks"'), indexSource.indexOf('data-panel="hardware"'));
  assert.doesNotMatch(performancePanel, /<p class="card-copy">|Visão geral das otimizações/);
  assert.match(performancePanel, /risk-pill[\s\S]*?id="safeTweaksSummary"[\s\S]*?Abrir Tweaks/);
  assert.match(tweakPanel, /id="tweakNotice"[\s\S]*?id="dismissTweakNotice"/);
  assert.doesNotMatch(tweakPanel, /restoreApplyHint|notice-warning/);
  assert.match(source, /function compactTweakRows\(\)/);
  assert.match(source, /details\.className = 'tweak-more'/);
  assert.match(source, /const fullDescription = description\?\.dataset\.more\?\.trim\(\) \|\| description\?\.textContent\.trim\(\) \|\| ''/);
  assert.match(source, /detailCopy\.textContent = translateUiText\(fullDescription\)/);
  assert.match(source, /checkbox\.closest\('\.tweak-item'\)\?\.querySelector\('\.tweak-more > p'\)/);
  assert.match(source, /medium: \['RISCO MÉDIO', 'risk-medium'\]/);
  assert.match(tweakPanel, /Requer confirmação e reinicialização\. O valor configurado não garante que o driver aplicou o recurso\./);
  assert.match(tweakPanel, /data-tweak-id="hags"/);
  assert.match(tweakPanel, /<p class="eyebrow">REQUER REINICIALIZAÇÃO<\/p>[\s\S]*?data-tweak-id="hags"/);
  assert.match(tweakPanel, /Mudanças feitas antes disso não são recuperáveis, e mudanças manuais posteriores serão sobrescritas/);
  assert.match(indexSource, /id="advancedConfirm"[\s\S]*id="tweakRiskConfirmed"/);
  assert.match(indexSource, /class="notice notice-warning restore-main-warning" role="alert"/);
  assert.match(indexSource, /O K-OPT não cria nem verifica pontos de restauração/);
  assert.match(styleSource, /\.notice-dismiss\s*\{/);
  assert.match(styleSource, /\.tweak-more summary\s*\{/);
  assert.match(styleSource, /\.tweak-item\s*\{[^}]*grid-template-columns:\s*minmax\(0,\s*1fr\)\s+auto\s+34px/s);
  assert.match(styleSource, /\.section-heading > div > p:last-child\s*\{[^}]*white-space:\s*normal;/s);
  assert.match(styleSource, /\.tweak-copy p\s*\{[^}]*white-space:\s*normal;/s);
  assert.doesNotMatch(styleSource, /\.tweak-copy p\s*\{[^}]*-webkit-line-clamp:/s);
  assert.match(styleSource, /@media\s*\(max-width:\s*900px\)\s*\{[^}]*\.tweak-groups\s*\{[^}]*grid-template-columns:\s*1fr/s);
  assert.match(styleSource, /\.tweak-groups\s*\{[^}]*gap:\s*16px;/s);
});

test('rendering tweak status registers the per-game list handlers once', () => {
  const { context } = createHarness([
    makeStatus('windows-game-mode', 'disabled'),
    makeStatus('high-performance-power-plan', 'disabled'),
    makeStatus('hags', 'disabled'),
  ]);

  context.renderTweaks();
  context.renderTweaks();

  assert.equal(context.addGameExecutableButton.listenerCounts.get('click'), 1);
  assert.equal(context.gameExecutableList.listenerCounts.get('click'), 1);
  assert.equal(context.gameExecutableList.listenerCounts.get('change'), 1);
});

test('validates selected game files as existing absolute Windows .exe paths', () => {
  const { context } = createHarness([]);

  assert.deepEqual(
    { ...context.validateSelectedGameExecutable('C:\\Games\\Sample.exe', true) },
    { executable: 'sample.exe', path: 'C:\\Games\\Sample.exe' },
  );
  assert.deepEqual(
    { ...context.validateSelectedGameExecutable('\\\\server\\share\\Sample.EXE', true) },
    { executable: 'sample.exe', path: '\\\\server\\share\\Sample.EXE' },
  );
  assert.equal(context.validateSelectedGameExecutable('C:\\Games\\Sample.exe', false), null);
  assert.equal(context.validateSelectedGameExecutable('C:\\Games\\Sample', true), null);
  assert.equal(context.validateSelectedGameExecutable('C:\\Games\\folder', true), null);
  assert.equal(context.validateSelectedGameExecutable('relative\\Sample.exe', true), null);
});

test('adds a picked executable with its matching name and saves the path automatically', async () => {
  const { context } = createHarness([]);
  context.window.koptApi.enabled = false;
  context.window.crypto = { randomUUID: () => '469c6e85-2aaf-4a21-9b2d-9add403ac121' };
  context.window.chrome = {
    webview: {
      postMessage: ({ requestId }) => context.pendingGameExecutablePickers.get(requestId)({
        path: 'C:\\Games\\Sample.exe',
        fileExists: true,
      }),
    },
  };
  let saves = 0;
  context.savePreferences = async () => { saves += 1; return true; };
  context.syncPreferencesControls = () => {};

  await context.addGameExecutableButton.listeners.get('click')();

  assert.deepEqual([...context.preferences.games], ['sample.exe']);
  assert.equal(context.preferences.gameExecutablePaths['sample.exe'], 'C:\\Games\\Sample.exe');
  assert.equal(saves, 1);
  assert.equal(context.gameExecutableList.children[0].children[0].children[0].children[2].textContent, 'Executável encontrado');
});

test('does not save a folder or a non-existent executable and shows a short inline error', async () => {
  const { context } = createHarness([]);
  context.window.crypto = { randomUUID: () => '469c6e85-2aaf-4a21-9b2d-9add403ac121' };
  context.window.chrome = {
    webview: {
      postMessage: ({ requestId }) => context.pendingGameExecutablePickers.get(requestId)({
        path: 'C:\\Games\\folder',
        fileExists: true,
      }),
    },
  };
  let saves = 0;
  context.savePreferences = async () => { saves += 1; return true; };

  await context.addGameExecutableButton.listeners.get('click')();

  assert.deepEqual([...context.preferences.games], []);
  assert.equal(saves, 0);
  assert.equal(context.gameExecutablePathError.textContent, 'Selecione um arquivo .exe existente.');
  assert.equal(context.gameExecutablePathError.hidden, false);
});

test('renders each game with its path, file presence, per-game controls, and remove action', () => {
  const { context } = createHarness([]);
  context.preferences.games = ['sample.exe'];
  context.preferences.gameExecutablePaths = { 'sample.exe': 'C:\\Games\\Sample.exe' };
  context.gameExecutableTweakStatuses.set('sample.exe', {
    fileExists: true,
    tweaks: new Map([
      ['high-performance-gpu', makeStatus('high-performance-gpu', 'enabled', true)],
      ['disable-fullscreen-optimizations', makeStatus('disable-fullscreen-optimizations', 'disabled')],
    ]),
  });

  context.renderGameExecutableTweakControls();

  const [card] = context.gameExecutableList.children;
  assert.equal(card.className, 'game-executable-card');
  assert.equal(card.dataset.executable, 'sample.exe');
  assert.equal(card.children[0].children[0].children[0].textContent, 'sample.exe');
  assert.equal(card.children[0].children[0].children[1].textContent, 'C:\\Games\\Sample.exe');
  assert.equal(card.children[0].children[0].children[2].textContent, 'Executável encontrado');
  assert.equal(card.children[0].children[1].dataset.removeExecutable, 'sample.exe');
  assert.equal(card.children[1].children.length, 2);
  assert.equal(card.children[1].children[0].children[1].children[1].checked, true);
});

test('uses a native .exe picker and keeps the path field non-editable', () => {
  assert.match(indexSource, /id="addGameExecutable"[^>]*>Adicionar jogo/);
  assert.match(indexSource, /id="gameExecutableList"/);
  assert.match(indexSource, /id="gameExecutablePathError"[^>]*role="alert"/);
  assert.doesNotMatch(indexSource, /id="gameTweakExecutable"|id="gameExecutablePathForm"|id="saveGameExecutablePath"/);
  assert.match(source, /action: 'selectGameExecutable'/);
  assert.match(source, /window\.koptApi\.getGameExecutableTweaks\(executable\)/);
  assert.match(indexSource, /O caminho é salvo localmente no backend e não é enviado a serviços externos/);
  assert.match(indexSource, /class="risk-pill risk-experimental">EXPERIMENTAL/);
});
