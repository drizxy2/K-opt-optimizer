'use strict';
let windowsTweakStatuses = new Map();
let tweakStatusLoadStarted = false;
let gameExecutableTweakStatuses = new Map();
let gameExecutableStatusRequests = new Map();
let gameExecutableTweakRequestPending = new Set();
let timerResolutionRequestPending = false;
const knownWindowsTweakIds = [
  'windows-game-mode',
  'high-performance-power-plan',
  'hags',
  'win32-priority-separation',
  'telemetry-service-pause',
  'advanced-registry-tuning',
  'game-bar-dvr-disable',
  'disable-background-apps-hkcu',
  'visual-effects-performance',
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
const observedStateLabels = {
  enabled: {
    'windows-game-mode': 'Ativação automática permitida no Windows',
    'high-performance-power-plan': 'Plano Alto desempenho selecionado',
    'telemetry-service-pause': 'DiagTrack pausado no Windows',
    hags: 'HAGS configurado como ativado',
    'game-bar-dvr-disable': 'Captura de jogos desativada no Windows',
    'disable-background-apps-hkcu': 'Execução em segundo plano limitada no Windows',
    'visual-effects-performance': 'Perfil de melhor desempenho visual selecionado',
    default: 'Ativado no Windows',
  },
  disabled: {
    'windows-game-mode': 'Ativação automática desativada no Windows',
    'high-performance-power-plan': 'Outro plano de energia selecionado',
    'telemetry-service-pause': 'DiagTrack não está pausado',
    hags: 'HAGS configurado como desativado',
    'game-bar-dvr-disable': 'Captura de jogos permitida no Windows',
    'disable-background-apps-hkcu': 'Execução em segundo plano permitida no Windows',
    'visual-effects-performance': 'Outro perfil de efeitos visuais selecionado',
    default: 'Desativado no Windows',
  },
  inferred_disabled: {
    hags: 'Sem configuração explícita · padrão do Windows',
    default: 'Sem configuração explícita · padrão do Windows',
  },
  system_default: {
    'windows-game-mode': 'Padrão do Windows',
    hags: 'Padrão do Windows · estado efetivo não confirmado',
    default: 'Padrão do Windows',
  },
  unavailable: { default: 'Estado indisponível' },
  not_applicable: { default: 'Não aplicável' },
  pending_validation: { default: 'Aguardando validação individual' },
  unsupported: { default: 'Leitura não suportada neste ambiente' },
  unknown: { default: 'Estado não identificado' },
};
const refreshHagsStateButton = document.getElementById('refreshHagsState');
const prioritySeparationValue = document.getElementById('win32PrioritySeparationValue');
const addGameExecutableButton = document.getElementById('addGameExecutable');
const gameExecutablePathError = document.getElementById('gameExecutablePathError');
const gameExecutableList = document.getElementById('gameExecutableList');
const pendingGameExecutablePickers = new Map();
const gameExecutableTweakDefinitions = [
  {
    id: 'high-performance-gpu',
    title: 'Preferir GPU de alto desempenho',
    description: 'Define a preferência gráfica do Windows somente para o executável selecionado. Desativar restaura a configuração anterior deste aplicativo.',
    label: 'Preferir GPU de alto desempenho para o jogo selecionado',
  },
  {
    id: 'disable-fullscreen-optimizations',
    title: 'Desativar otimizações de tela cheia',
    description: 'Altera a camada de compatibilidade somente para o executável selecionado. O efeito pode variar por jogo; desativar restaura a configuração anterior.',
    label: 'Desativar otimizações de tela cheia para o jogo selecionado',
  },
];

window.chrome?.webview?.addEventListener('message', (event) => {
  const response = event.data;
  if (response?.action !== 'gameExecutableSelected' ||
      typeof response.requestId !== 'string' ||
      !pendingGameExecutablePickers.has(response.requestId)) return;

  const resolve = pendingGameExecutablePickers.get(response.requestId);
  pendingGameExecutablePickers.delete(response.requestId);
  resolve(response);
});

function compactTweakRows() {
  document.querySelectorAll('.tweak-item').forEach((item) => {
    if (item.dataset.compact === 'true') return;
    const checkbox = item.querySelector('.tweak-checkbox, .game-executable-tweak-checkbox, #timerResolutionToggle');
    const heading = item.querySelector('.tweak-copy h4');
    if (!checkbox || !heading) return;

    const id = checkbox.dataset.tweakId ||
      checkbox.dataset.gameTweakId ||
      (checkbox.id === 'timerResolutionToggle' ? 'system-timer-resolution' : '');
    const description = item.querySelector('.tweak-copy > p');
    const fullDescription = description?.dataset.more?.trim() || description?.textContent.trim() || '';
    const details = document.createElement('details');
    details.className = 'tweak-more';
    const summary = document.createElement('summary');
    summary.textContent = translateUiText('Saiba mais');
    details.append(summary);
    if (fullDescription) {
      const detailCopy = document.createElement('p');
      detailCopy.textContent = translateUiText(fullDescription);
      details.append(detailCopy);
    }

    item.querySelectorAll(
      '.field-label, select, .tweak-state, [data-observed-state-for]',
    ).forEach((element) => {
      details.append(element);
    });
    description?.insertAdjacentElement('afterend', details);
    if (description && (id === 'hags' || id === 'telemetry-service-pause')) {
      description.classList.add('tweak-warning');
    }

    const risk = checkbox.dataset.risk ||
      (id === 'hags' ? 'medium' : id === 'telemetry-service-pause' ? 'advanced' :
        item.closest('.experimental-tweaks') ? 'experimental' : 'safe');
    const riskLabels = {
      safe: ['BAIXO RISCO', 'risk-safe'],
      medium: ['RISCO MÉDIO', 'risk-medium'],
      advanced: ['AVANÇADO', 'risk-advanced'],
      experimental: ['EXPERIMENTAL', 'risk-experimental'],
    };
    const [riskLabel, riskClass] = riskLabels[risk] || riskLabels.experimental;
    const badge = document.createElement('span');
    badge.className = `risk-pill ${riskClass} tweak-risk`;
    badge.textContent = riskLabel;
    item.append(badge);
    item.dataset.compact = 'true';
  });
}

compactTweakRows();

function translateUiText(source) {
  return window.KOptI18n?.translate(source) || source;
}

document.getElementById('dismissTweakNotice').addEventListener('click', () => {
  document.getElementById('tweakNotice').hidden = true;
});

function activateTab(tabName, moveFocus = false) {
  tabButtons.forEach((button) => {
    const isSelected = button.dataset.tab === tabName;
    button.classList.toggle('active', isSelected);
    button.setAttribute('aria-selected', String(isSelected));
    button.tabIndex = isSelected ? 0 : -1;
    if (isSelected && moveFocus) button.focus();
  });
  tabPanels.forEach((panel) => {
    const isActive = panel.dataset.panel === tabName;
    panel.classList.toggle('active-panel', isActive);
    panel.hidden = !isActive;
  });
}

tabButtons.forEach((button, index) => {
  button.addEventListener('click', () => activateTab(button.dataset.tab));
  button.addEventListener('keydown', (event) => {
    let nextIndex;
    if (event.key === 'ArrowRight') nextIndex = (index + 1) % tabButtons.length;
    if (event.key === 'ArrowLeft') nextIndex = (index - 1 + tabButtons.length) % tabButtons.length;
    if (event.key === 'Home') nextIndex = 0;
    if (event.key === 'End') nextIndex = tabButtons.length - 1;
    if (nextIndex !== undefined) {
      event.preventDefault();
      activateTab(tabButtons[nextIndex].dataset.tab, true);
    }
  });
});

document.querySelectorAll('[data-open-tab]').forEach((button) => {
  button.addEventListener('click', () => activateTab(button.dataset.openTab));
});

function renderTweaks() {
  if (!window.timerResolutionStatusRequested &&
      window.koptApi?.enabled &&
      typeof window.koptApi.getTimerResolution === 'function') {
    window.timerResolutionStatusRequested = true;
    void refreshTimerResolutionStatus();
  }

  tweakCheckboxes.forEach((checkbox) => {
    const id = checkbox.dataset.tweakId;
    const status = windowsTweakStatuses.get(id);
    const observedState = status?.observedState;
    const isHags = id === 'hags';
    if (id === 'win32-priority-separation' && status) {
      const configuredValue = status.configuredValue;
      prioritySeparationValue.value = [0x26, 0x2A].includes(configuredValue)
        ? String(configuredValue)
        : '38';
      prioritySeparationValue.disabled = !status.available || !window.koptApi?.enabled;
    }
    const valueSelect = document.querySelector(`[data-value-for="${id}"]`);
    if (valueSelect) {
      const allowedValues = [...valueSelect.options].map((option) => Number(option.value));
      valueSelect.value = allowedValues.includes(status?.configuredValue)
        ? String(status.configuredValue)
        : valueSelect.querySelector('option[selected]')?.value || valueSelect.options[0]?.value || '';
      valueSelect.disabled = !status?.available || !window.koptApi?.enabled;
    }
    if (isHags) {
      checkbox.checked = observedState === 'enabled';
      checkbox.indeterminate = ['inferred_disabled', 'unavailable', 'unsupported', 'unknown'].includes(observedState);
    } else {
      checkbox.checked = status
        ? status.enabled || (observedState === 'enabled' && !status.enabled)
        : window.koptApi?.enabled && preferences.tweaks[id] === true;
      checkbox.indeterminate = !status?.enabled &&
        ['system_default', 'unavailable', 'unsupported', 'unknown'].includes(observedState);
    }
    const activeOutsideKopt =
      id === 'telemetry-service-pause' &&
      observedState === 'enabled' &&
      !status?.rollbackBackupAvailable;
    checkbox.disabled =
      !window.koptApi?.enabled ||
      !status?.available ||
      !status?.originalSnapshotAvailable ||
      ['unavailable', 'unsupported', 'unknown', 'pending_validation'].includes(observedState) ||
      activeOutsideKopt;
    const label = document.querySelector(`[data-state-for="${id}"]`);
    if (label) {
      const labels = observedStateLabels[observedState];
      const labelText = labels?.[id] || labels?.default || (
        window.koptApi?.enabled ? 'Aguardando consulta ao Windows' : 'Backend desconectado'
      );
      label.textContent = id === 'visual-effects-performance' || id === 'win32-priority-separation'
        ? translateUiText(labelText)
        : labelText;
      label.title = status?.limitation || '';
      label.classList.toggle('is-applied', observedState === 'enabled');
      label.classList.toggle(
        'is-unavailable',
        !observedState ||
          ['unavailable', 'unsupported', 'unknown', 'pending_validation'].includes(observedState),
      );
      label.classList.remove('is-pending');
    }
    const observedStateElement = document.querySelector(`[data-observed-state-for="${id}"]`);
    if (observedStateElement) {
      const observedDetails = {
        enabled: {
          'windows-game-mode': 'O Windows permite a ativação automática do Modo de Jogo; isso não confirma se um jogo está usando o recurso agora.',
          'high-performance-power-plan': 'O plano Alto desempenho está selecionado no Windows.',
          'telemetry-service-pause': 'O serviço DiagTrack está parado e configurado para não iniciar automaticamente.',
          hags: 'HAGS está configurado como ativado; o efeito do driver pode depender de reinicialização.',
          'win32-priority-separation': 'O Windows tem um dos valores selecionáveis definido. Reinicie o computador para que o escalonador possa reler a configuração.',
          'game-bar-dvr-disable': 'As configurações de Game DVR observadas estão desativadas. Isso pode afetar gravações, capturas e recursos relacionados a jogos.',
          'disable-background-apps-hkcu': 'O Windows está configurado para limitar a execução em segundo plano de aplicativos para este usuário.',
          'visual-effects-performance': 'O perfil de desempenho visual do Windows está selecionado para este usuário; isso não comprova ganho em jogos.',
        }[id] || 'A configuração está ativa no Windows.',
        disabled: {
          'windows-game-mode': 'A ativação automática do Modo de Jogo está desativada nas configurações do Windows.',
          'high-performance-power-plan': 'Outro plano de energia está selecionado no Windows.',
          'telemetry-service-pause': 'O Windows pode iniciar o DiagTrack conforme o modo de inicialização atual.',
          hags: 'HAGS está configurado como desativado no Windows.',
          'win32-priority-separation': 'O Windows está usando outro valor; o ajuste oferecido pelo K-OPT não está ativo.',
          'game-bar-dvr-disable': 'As configurações de Game DVR observadas permitem captura. Isso não garante que todos os aplicativos usem esse recurso.',
          'disable-background-apps-hkcu': 'O Windows não está configurado para bloquear globalmente a execução em segundo plano por esta opção.',
          'visual-effects-performance': 'O Windows está usando outro perfil visual; nenhuma alteração foi aplicada pelo K-OPT.',
        }[id] || 'A configuração está desativada no Windows.',
        inferred_disabled: 'HwSchMode não está definido. O Windows/driver decide o comportamento padrão; o K-OPT não confirma se HAGS está efetivamente ativo ou desativado.',
        system_default: {
          'windows-game-mode': 'Não há uma configuração explícita para a ativação automática do Modo de Jogo.',
          hags: 'O valor não está definido; o estado efetivo do Windows/driver não foi confirmado.',
          'win32-priority-separation': 'O valor não está definido explicitamente; o Windows usa seu comportamento padrão.',
        }[id] || 'O Windows está usando a configuração padrão.',
        unavailable: id === 'telemetry-service-pause'
          ? 'Não foi possível consultar o serviço DiagTrack; nenhum estado é presumido.'
          : status?.requestFailed
            ? 'Não foi possível consultar o backend. Veja a mensagem de erro e o log mais recente.'
            : 'O backend não conseguiu ler o estado do Windows.',
        not_applicable: 'Nenhuma alteração é executada.',
        pending_validation: 'A lista de ajustes foi recebida. Cada alteração será avaliada separadamente; nenhuma será aplicada antes de validar segurança, compatibilidade e restauração.',
        unsupported: 'Leitura disponível somente no Windows.',
        unknown: 'O valor observado não é reconhecido; estado atual não identificado.',
      };
      const detail = observedDetails[observedState];
      const detailText = detail
        ? typeof detail === 'string' ? detail : detail[id] || 'Estado não identificado.'
        : (window.koptApi?.enabled
          ? 'Estado do Windows não consultado; atualize para tentar novamente.'
          : 'Conecte o backend para consultar o estado do Windows.');
      observedStateElement.textContent = id === 'visual-effects-performance' || id === 'win32-priority-separation'
        ? translateUiText(detailText)
        : detailText;
      if (status?.rollbackBackupAvailable) {
        observedStateElement.textContent += ` ${id === 'win32-priority-separation'
          ? translateUiText('O K-OPT mantém um backup para restauração.')
          : 'O K-OPT mantém um backup para restauração.'}`;
      }
      if (activeOutsideKopt) {
        observedStateElement.textContent += ' O controle fica bloqueado porque o K-OPT não tem um backup próprio para restaurar essa configuração.';
      }
      if (id === 'win32-priority-separation' && Number.isInteger(status?.configuredValue)) {
        observedStateElement.textContent += ` ${translateUiText('Valor atual:')} 0x${status.configuredValue.toString(16).toUpperCase()}.`;
      } else if (Number.isInteger(status?.configuredValue)) {
        observedStateElement.textContent += ` Valor atual: ${status.configuredValue}.`;
      }
      if (id === 'system-responsiveness' && status?.configuredValue === 0) {
        observedStateElement.textContent += ' O MMCSS trata valores abaixo de 10 como 20.';
      }
      if (id === 'mmcss-games-gpu-priority') {
        observedStateElement.textContent += ' A documentação do Windows informa que este campo não é usado pelo MMCSS.';
      }
    }
  });
  updateApplyButton();
  const stateSummary = (ids) => {
    const states = ids.map((id) => windowsTweakStatuses.get(id)?.observedState);
    const enabled = states.filter((state) => state === 'enabled').length;
    const disabled = states.filter((state) => state === 'disabled').length;
    const unconfirmed = ids.length - enabled - disabled;
    const summary = [
      `${enabled} ${translateUiText(enabled === 1 ? 'ativo' : 'ativos')}`,
      `${disabled} ${translateUiText(disabled === 1 ? 'inativo' : 'inativos')}`,
    ];
    if (unconfirmed > 0) {
      summary.push(`${unconfirmed} ${translateUiText('sem confirmação')}`);
    }
    return summary.join(' · ');
  };
  document.getElementById('safeTweaksSummary').textContent =
    stateSummary(['windows-game-mode', 'high-performance-power-plan']);
  document.getElementById('rebootTweaksSummary').textContent = stateSummary(['hags']);
  document.getElementById('advancedTweaksSummary').textContent =
    stateSummary(['telemetry-service-pause', 'win32-priority-separation']);
  refreshHagsStateButton.disabled = !window.koptApi?.enabled;
  renderGameExecutableTweakControls();

  if (!tweakStatusLoadStarted && window.koptApi?.enabled) {
    tweakStatusLoadStarted = true;
    void refreshWindowsTweakStatuses();
  }

  async function refreshTimerResolutionStatus() {
    const toggle = document.getElementById('timerResolutionToggle');
    const state = document.getElementById('timerResolutionState');
    if (!window.koptApi?.enabled) {
      toggle.disabled = true;
      state.textContent = translateUiText('Disponível somente com a API e o serviço do Windows instalados.');
      return;
    }

    try {
      const result = await window.koptApi.getTimerResolution();
      toggle.checked = result.enabled === true;
      preferences.tweaks['system-timer-resolution'] = result.enabled === true;
      toggle.disabled = Boolean(result.error) || timerResolutionRequestPending;
      state.textContent = result.error
        ? result.error
        : result.applied
          ? translateUiText('Solicitação de 1 ms ativa no serviço do Windows.')
          : translateUiText('Solicitação de 1 ms desativada no serviço do Windows.');
      state.classList.toggle('is-unavailable', Boolean(result.error));
      state.classList.toggle('is-applied', result.applied === true && result.enabled === true);
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      toggle.disabled = true;
      const installHint = error?.code === 'TIMER_SERVICE_UNAVAILABLE'
        ? ' Verifique se o serviço está iniciado; se não estiver instalado, execute install-timer-service.cmd como Administrador na pasta do pacote e reinicie o K-OPT.'
        : '';
      state.textContent = `${describeApiFailure(error)}${installHint}`;
      state.classList.add('is-unavailable');
    }
  }

  document.getElementById('timerResolutionToggle').addEventListener('change', async (event) => {
    const toggle = event.currentTarget;
    const previous = !toggle.checked;
    timerResolutionRequestPending = true;
    toggle.disabled = true;
    try {
      const result = await window.koptApi.setTimerResolution(toggle.checked);
      if (result.enabled !== toggle.checked || result.applied !== toggle.checked || result.error) {
        throw new Error(result.error || 'O serviço não confirmou o estado solicitado.');
      }
      preferences.tweaks['system-timer-resolution'] = result.enabled;
      document.getElementById('timerResolutionState').textContent = result.enabled
        ? translateUiText('Solicitação de 1 ms ativa no serviço do Windows.')
        : translateUiText('Solicitação de 1 ms desativada no serviço do Windows.');
      document.getElementById('timerResolutionState').classList.toggle('is-applied', result.enabled);
      document.getElementById('timerResolutionState').classList.remove('is-unavailable');
      reportResult(result.enabled
        ? 'Solicitação de 1 ms ativada no serviço do Windows e mantida até desativar esta opção. O Windows não garante que isso altere a resolução do temporizador do jogo.'
        : 'Solicitação de 1 ms desativada e liberação confirmada pelo serviço do Windows.');
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      toggle.checked = previous;
      reportResult(`Não foi possível confirmar a alteração do temporizador: ${describeApiFailure(error)}`, true);
      try {
        await refreshTimerResolutionStatus();
      } catch (refreshError) {
        reportKoptDiagnosticError('Frontend', refreshError);
        reportResult(`Estado do temporizador também indisponível: ${describeApiFailure(refreshError)}`, true);
      }
    } finally {
      timerResolutionRequestPending = false;
      if (!toggle.disabled) toggle.disabled = false;
      else if (window.koptApi?.enabled) void refreshTimerResolutionStatus();
    }
  });
}

function setGameExecutablePathError(message = '') {
  gameExecutablePathError.textContent = message ? translateUiText(message) : '';
  gameExecutablePathError.hidden = !message;
}

function validateSelectedGameExecutable(path, fileExists) {
  if (typeof path !== 'string' || !fileExists) return null;
  const normalizedPath = path.trim();
  if (!/^(?:[a-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+)/i.test(normalizedPath) ||
      /["\u0000-\u001f]/.test(normalizedPath)) return null;
  const executable = normalizedPath.split(/[\\/]/).pop();
  if (!executable || !/^[a-z0-9][a-z0-9._ -]*\.exe$/i.test(executable)) return null;
  return { executable: executable.toLowerCase(), path: normalizedPath };
}

function requestGameExecutableSelection() {
  const webview = window.chrome?.webview;
  if (!webview?.postMessage || typeof window.crypto?.randomUUID !== 'function') {
    return Promise.reject(new Error('O seletor de arquivos está disponível no aplicativo K-OPT para Windows.'));
  }

  const requestId = window.crypto.randomUUID();
  return new Promise((resolve, reject) => {
    pendingGameExecutablePickers.set(requestId, resolve);
    try {
      webview.postMessage({ action: 'selectGameExecutable', requestId });
    } catch (error) {
      pendingGameExecutablePickers.delete(requestId);
      reject(error);
    }
  });
}

async function addGameExecutableFromPicker() {
  if (addGameExecutableButton.disabled) return;
  addGameExecutableButton.disabled = true;
  setGameExecutablePathError();
  try {
    const selection = await requestGameExecutableSelection();
    if (selection.error === true) {
      setGameExecutablePathError('Não foi possível selecionar o executável.');
      return;
    }
    if (!selection.path && selection.fileExists !== true) return;

    const selected = validateSelectedGameExecutable(selection.path, selection.fileExists === true);
    if (!selected) {
      setGameExecutablePathError('Selecione um arquivo .exe existente.');
      return;
    }

    if (!preferences.games.includes(selected.executable) &&
        preferences.games.length >= MAX_TRACKED_ENTRIES) {
      setGameExecutablePathError('A lista de jogos atingiu o limite permitido.');
      return;
    }

    const previousGames = preferences.games;
    const previousPaths = preferences.gameExecutablePaths;
    const previousPath = previousPaths[selected.executable];
    if (previousPath && previousPath.toLowerCase() !== selected.path.toLowerCase()) {
      setGameExecutablePathError('Este jogo já está associado a outro arquivo.');
      return;
    }

    preferences.games = preferences.games.includes(selected.executable)
      ? [...preferences.games]
      : [...preferences.games, selected.executable];
    preferences.gameExecutablePaths = {
      ...preferences.gameExecutablePaths,
      [selected.executable]: selected.path,
    };
    if (!await savePreferences()) {
      preferences.games = previousGames;
      preferences.gameExecutablePaths = previousPaths;
      syncPreferencesControls();
      setGameExecutablePathError('Não foi possível salvar o jogo neste computador.');
      return;
    }

    gameExecutableTweakStatuses.delete(selected.executable);
    syncPreferencesControls();
    if (window.koptApi?.enabled) {
      await refreshGameExecutableTweakStatuses(selected.executable);
    } else {
      gameExecutableTweakStatuses.set(selected.executable, { fileExists: true, tweaks: new Map() });
      renderGameExecutableTweakControls();
    }
    reportResult(`${selected.executable} adicionado e salvo somente neste computador.`);
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    setGameExecutablePathError(
      error?.message?.includes('disponível no aplicativo')
        ? error.message
        : 'Não foi possível selecionar o executável.',
    );
  } finally {
    addGameExecutableButton.disabled = false;
  }
}

function createGameExecutableTweakRow(executable, definition, status, pending) {
  const item = document.createElement('article');
  item.className = 'tweak-item';

  const copy = document.createElement('div');
  copy.className = 'tweak-copy';
  const heading = document.createElement('h4');
  heading.textContent = translateUiText(definition.title);
  const description = document.createElement('p');
  description.textContent = translateUiText(definition.description);
  const state = document.createElement('span');
  state.className = 'tweak-state';
  state.textContent = status
    ? status.observedState === 'enabled'
      ? translateUiText('Ativo para este aplicativo')
      : status.observedState === 'disabled' || status.observedState === 'system_default'
        ? translateUiText('Desativado para este aplicativo')
        : translateUiText(status.limitation || 'Estado do aplicativo indisponível')
    : translateUiText('Consultando estado do aplicativo…');
  state.title = status?.limitation || '';
  state.classList.toggle('is-applied', status?.observedState === 'enabled');
  state.classList.toggle('is-unavailable', !status?.available);
  copy.append(heading, description, state);

  const control = document.createElement('label');
  control.className = 'switch';
  const accessibleLabel = document.createElement('span');
  accessibleLabel.className = 'sr-only';
  accessibleLabel.textContent = `${translateUiText(definition.label)}: ${executable}`;
  const checkbox = document.createElement('input');
  checkbox.className = 'game-executable-tweak-checkbox';
  checkbox.type = 'checkbox';
  checkbox.dataset.gameTweakId = definition.id;
  checkbox.dataset.executable = executable;
  checkbox.checked = status?.observedState === 'enabled';
  checkbox.indeterminate = !status || ['unavailable', 'unsupported', 'unknown'].includes(status.observedState);
  checkbox.disabled = !window.koptApi?.enabled ||
    !status?.available ||
    !status?.originalSnapshotAvailable ||
    pending;
  const track = document.createElement('span');
  track.className = 'switch-track';
  track.setAttribute('aria-hidden', 'true');
  control.append(accessibleLabel, checkbox, track);
  item.append(copy, control);
  return item;
}

function renderGameExecutableTweakControls() {
  gameExecutableList.replaceChildren();
  if (preferences.games.length === 0) {
    const empty = document.createElement('p');
    empty.className = 'field-hint';
    empty.textContent = translateUiText('Cadastre um jogo primeiro');
    gameExecutableList.append(empty);
  }

  preferences.games.forEach((executable) => {
    const path = preferences.gameExecutablePaths?.[executable] || '';
    const gameStatus = gameExecutableTweakStatuses.get(executable);
    const card = document.createElement('article');
    card.className = 'game-executable-card';
    card.dataset.executable = executable;

    const heading = document.createElement('div');
    heading.className = 'game-executable-card-heading';
    const info = document.createElement('div');
    const name = document.createElement('h4');
    name.textContent = executable;
    const executablePath = document.createElement('code');
    executablePath.className = 'game-executable-path';
    executablePath.textContent = path || translateUiText('Caminho do jogo não configurado');
    const found = document.createElement('span');
    found.className = 'game-executable-found';
    found.textContent = gameStatus
      ? gameStatus.fileExists === true
        ? translateUiText('Executável encontrado')
        : gameStatus.fileExists === false
          ? translateUiText('Executável não encontrado')
          : translateUiText('Não foi possível verificar o executável')
      : path
        ? translateUiText(window.koptApi?.enabled ? 'Verificando executável…' : 'Disponibilidade não verificada')
        : translateUiText('Caminho do jogo não configurado');
    found.classList.toggle('is-applied', gameStatus?.fileExists === true);
    found.classList.toggle('is-unavailable', gameStatus?.fileExists === false);
    info.append(name, executablePath, found);

    const remove = document.createElement('button');
    remove.className = 'button button-secondary game-executable-remove';
    remove.type = 'button';
    remove.dataset.removeExecutable = executable;
    remove.textContent = translateUiText('Remover');
    remove.disabled = gameExecutableTweakRequestPending.has(executable) ||
      gameExecutableStatusRequests.has(executable);
    heading.append(info, remove);
    card.append(heading);

    const controls = document.createElement('div');
    controls.className = 'tweak-list';
    gameExecutableTweakDefinitions.forEach((definition) => {
      controls.append(createGameExecutableTweakRow(
        executable,
        definition,
        gameStatus?.tweaks.get(definition.id),
        gameExecutableTweakRequestPending.has(executable),
      ));
    });
    card.append(controls);
    gameExecutableList.append(card);

    if (path && window.koptApi?.enabled && !gameStatus && !gameExecutableStatusRequests.has(executable)) {
      void refreshGameExecutableTweakStatuses(executable);
    }
  });
}

async function refreshGameExecutableTweakStatuses(executable) {
  const path = preferences.gameExecutablePaths?.[executable];
  if (!executable || !window.koptApi?.enabled || !path ||
      !preferences.games.includes(executable)) return;
  const pendingRequest = gameExecutableStatusRequests.get(executable);
  if (pendingRequest) return pendingRequest;

  const request = Promise.resolve().then(async () => {
    try {
      const response = await window.koptApi.getGameExecutableTweaks(executable);
      if (response?.executable !== executable || typeof response.fileExists !== 'boolean' ||
          !Array.isArray(response?.tweaks)) {
        throw new TypeError('A API retornou um estado por aplicativo inválido.');
      }
      if (!preferences.games.includes(executable) ||
          preferences.gameExecutablePaths?.[executable] !== path) return;
      const entries = new Map(response.tweaks.map((status) => [status?.id, status]));
      const backupEntries = [...entries.values()].filter((status) => status?.available);
      const backupStatus = document.getElementById('originalSettingsBackupStatus');
      if (backupStatus && backupEntries.some((status) => !status.originalSnapshotAvailable)) {
        backupStatus.textContent = translateUiText('Alguns ajustes estão bloqueados porque o backup original não foi confirmado.');
        backupStatus.classList.add('is-unavailable');
      }
      gameExecutableTweakStatuses.set(executable, {
        fileExists: response.fileExists,
        tweaks: new Map(gameExecutableTweakDefinitions.map(({ id }) => [id, entries.get(id)])),
      });
    } catch (error) {
      if (preferences.games.includes(executable) &&
          preferences.gameExecutablePaths?.[executable] === path) {
        reportKoptDiagnosticError('Frontend', error);
        gameExecutableTweakStatuses.set(executable, {
          fileExists: null,
          tweaks: new Map(gameExecutableTweakDefinitions.map(({ id }) => [id, {
            id,
            available: false,
            observedState: 'unavailable',
            limitation: describeApiFailure(error),
          }])),
        });
        reportResult(`Não foi possível verificar ${executable}: ${describeApiFailure(error)}`, true);
      }
    } finally {
      if (gameExecutableStatusRequests.get(executable) === request) {
        gameExecutableStatusRequests.delete(executable);
      }
      renderGameExecutableTweakControls();
    }
  });
  gameExecutableStatusRequests.set(executable, request);
  renderGameExecutableTweakControls();
  return request;
}

async function removeGameExecutable(executable) {
  const status = gameExecutableTweakStatuses.get(executable);
  const activeTweaks = gameExecutableTweakDefinitions
    .map(({ id }) => status?.tweaks.get(id))
    .filter((tweak) => tweak &&
      (tweak.observedState === 'enabled' || tweak.rollbackBackupAvailable === true));
  if (activeTweaks.length > 0) {
    const confirmed = window.confirm(
      `Remover ${executable}? O K-OPT tentará restaurar os ajustes ativos antes de remover o caminho salvo.`,
    );
    if (!confirmed) return;
    if (!status.fileExists) {
      reportResult(`Não é possível remover ${executable}: o arquivo não foi encontrado para restaurar os ajustes ativos.`, true);
      return;
    }

    gameExecutableTweakRequestPending.add(executable);
    renderGameExecutableTweakControls();
    try {
      for (const tweak of activeTweaks) {
        const result = await window.koptApi.applyGameExecutableTweak(executable, tweak.id, {
          enabled: false,
          informedConfirmation: true,
          rollbackBackupAcknowledged: true,
        });
        if (result?.success !== true) {
          throw new Error(result?.message || 'O backend não confirmou a restauração.');
        }
      }
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      await refreshGameExecutableTweakStatuses(executable);
      reportResult(`Não foi possível restaurar os ajustes de ${executable}: ${describeApiFailure(error)}`, true);
      return;
    } finally {
      gameExecutableTweakRequestPending.delete(executable);
      renderGameExecutableTweakControls();
    }
  }

  if (await removeTrackedEntry('games', executable)) {
    gameExecutableTweakStatuses.delete(executable);
    gameExecutableStatusRequests.delete(executable);
    renderGameExecutableTweakControls();
  }
}

addGameExecutableButton.addEventListener('click', addGameExecutableFromPicker);

gameExecutableList.addEventListener('click', (event) => {
  const removeButton = event.target.closest('[data-remove-executable]');
  if (removeButton) void removeGameExecutable(removeButton.dataset.removeExecutable);
});

gameExecutableList.addEventListener('change', async (event) => {
  const checkbox = event.target.closest('.game-executable-tweak-checkbox');
  if (!checkbox) return;
  const executable = checkbox.dataset.executable;
  const id = checkbox.dataset.gameTweakId;
  const status = gameExecutableTweakStatuses.get(executable)?.tweaks.get(id);
  if (!status?.available || !window.koptApi?.enabled) {
    renderGameExecutableTweakControls();
    return;
  }

  const enabled = checkbox.checked;
  const definition = gameExecutableTweakDefinitions.find((item) => item.id === id);
  const confirmed = window.confirm(
    `${enabled ? 'Ativar' : 'Desativar/restaurar'} ${translateUiText(definition.title)} somente para ${executable}?\n\n` +
    'O Windows pode se comportar de forma diferente neste aplicativo. Não há ganho de desempenho comprovado; o K-OPT salva e verifica o estado anterior antes da alteração.',
  );
  if (!confirmed) {
    checkbox.checked = status.observedState === 'enabled';
    return;
  }

  gameExecutableTweakRequestPending.add(executable);
  renderGameExecutableTweakControls();
  try {
    const result = await window.koptApi.applyGameExecutableTweak(executable, id, {
      enabled,
      informedConfirmation: true,
      rollbackBackupAcknowledged: true,
    });
    if (result?.success !== true) throw new Error(result?.message || 'O backend não confirmou o ajuste.');
    gameExecutableTweakStatuses.delete(executable);
    await refreshGameExecutableTweakStatuses(executable);
    reportResult(`${translateUiText(definition.title)} para ${executable}: estado confirmado pelo Windows.`);
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    await refreshGameExecutableTweakStatuses(executable);
    reportResult(`Não foi possível alterar ${translateUiText(definition.title)} para ${executable}: ${describeApiFailure(error)}`, true);
  } finally {
    gameExecutableTweakRequestPending.delete(executable);
    renderGameExecutableTweakControls();
  }
});

refreshHagsStateButton.addEventListener('click', async () => {
  refreshHagsStateButton.disabled = true;
  refreshHagsStateButton.textContent = 'Consultando estado…';
  await refreshWindowsTweakStatuses();
  refreshHagsStateButton.disabled = false;
  refreshHagsStateButton.textContent = 'Atualizar estados do Windows';
});

async function refreshWindowsTweakStatuses() {
  try {
    const result = await window.koptApi.getTweaks();
    const entries = Array.isArray(result?.tweaks)
      ? result.tweaks.filter((entry) => entry && typeof entry === 'object' && typeof entry.id === 'string')
      : [];
    const entriesById = new Map(entries.map((entry) => [entry?.id, entry]));
    windowsTweakStatuses = new Map(knownWindowsTweakIds.map((id) => [
      id,
      entriesById.get(id) || {
        id,
        enabled: false,
        available: false,
        requiresAdministrator: ['hags', 'telemetry-service-pause', 'win32-priority-separation'].includes(id),
        rebootRequired: ['hags', 'win32-priority-separation'].includes(id),
        limitation: 'O backend não retornou o estado deste ajuste.',
        observedState: 'unavailable',
      },
    ]));
    entries.forEach((entry) => {
      if (Object.hasOwn(preferences.tweaks, entry.id)) preferences.tweaks[entry.id] = entry.enabled;
    });
    const availableEntries = entries.filter((entry) => entry.available);
    const backedUpEntries = availableEntries.filter((entry) => entry.originalSnapshotAvailable);
    const backupStatus = document.getElementById('originalSettingsBackupStatus');
    if (backupStatus) {
      backupStatus.textContent = backedUpEntries.length === availableEntries.length
        ? translateUiText('Backup local verificado.')
        : translateUiText('Alguns ajustes estão bloqueados porque o backup original não foi confirmado.');
      backupStatus.classList.toggle('is-unavailable', backedUpEntries.length !== availableEntries.length);
    }
    renderTweaks();
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    const backupStatus = document.getElementById('originalSettingsBackupStatus');
    if (backupStatus) {
      backupStatus.textContent = `${translateUiText('O backup original não pôde ser confirmado; os ajustes permanecem bloqueados.')} ${describeApiFailure(error)}`;
      backupStatus.classList.add('is-unavailable');
    }
    windowsTweakStatuses = new Map(knownWindowsTweakIds.map((id) => [id, {
      id,
      enabled: false,
      available: false,
      requiresAdministrator: ['hags', 'telemetry-service-pause', 'win32-priority-separation'].includes(id),
      rebootRequired: ['hags', 'win32-priority-separation'].includes(id),
      limitation: 'estado do backend indisponível',
      observedState: 'unavailable',
      requestFailed: true,
    }]));
    renderTweaks();
    reportResult(`Estado real dos ajustes indisponível; controles bloqueados: ${describeApiFailure(error)}`, true);
  }
}

function getChangedTweaks() {
  return tweakCheckboxes.filter((checkbox) => {
    const status = windowsTweakStatuses.get(checkbox.dataset.tweakId);
    const valueSelect = document.querySelector(`[data-value-for="${checkbox.dataset.tweakId}"]`);
    const valueChanged = checkbox.checked && (
      (checkbox.dataset.tweakId === 'win32-priority-separation' &&
        Number(prioritySeparationValue.value) !== status?.configuredValue) ||
      Boolean(valueSelect && Number(valueSelect.value) !== status?.configuredValue)
    );
    return !checkbox.disabled &&
      status?.available &&
      (status.enabled !== checkbox.checked || valueChanged);
  });
}

function updateApplyButton() {
  const changed = getChangedTweaks();
  applyTweaksButton.disabled = changed.length === 0 || !window.koptApi?.enabled;
  changed.forEach((checkbox) => {
    const label = document.querySelector(`[data-state-for="${checkbox.dataset.tweakId}"]`);
    if (label) {
      label.textContent = translateUiText(
        checkbox.checked ? 'Pendente · ativar' : 'Pendente · restaurar valor original',
      );
      if (checkbox.checked && (
        checkbox.dataset.tweakId === 'win32-priority-separation' ||
        document.querySelector(`[data-value-for="${checkbox.dataset.tweakId}"]`)
      )) {
        const valueSelect = document.querySelector(`[data-value-for="${checkbox.dataset.tweakId}"]`);
        const value = Number(valueSelect?.value ?? prioritySeparationValue.value);
        const pendingValue = checkbox.dataset.tweakId === 'win32-priority-separation'
          ? `0x${value.toString(16).toUpperCase()}`
          : String(value);
        label.textContent = translateUiText('Pendente · definir {0}').replace('{0}', pendingValue);
      }
      label.classList.add('is-pending');
      label.classList.remove('is-applied');
    }
  });
}

tweakCheckboxes.forEach((checkbox) => checkbox.addEventListener('change', updateApplyButton));
prioritySeparationValue.addEventListener('change', updateApplyButton);
document.querySelectorAll('[data-value-for]').forEach((select) => {
  select.addEventListener('change', updateApplyButton);
});

async function commitTweaks(changes) {
  if (changes.length === 0) {
    updateApplyButton();
    return;
  }
  applyTweaksButton.disabled = true;
  const completed = [];
  const failures = [];
  for (let index = 0; index < changes.length; index += 1) {
    const checkbox = changes[index];
    const id = checkbox.dataset.tweakId;
    const status = windowsTweakStatuses.get(id);
    reportResult(`Aplicando ajuste ${index + 1} de ${changes.length}: ${tweakNames[id]}.`);
    try {
      const valueSelect = document.querySelector(`[data-value-for="${id}"]`);
      const result = await window.koptApi.applyTweak(
        id,
        {
          enabled: checkbox.checked,
          informedConfirmation: true,
          rollbackBackupAcknowledged: true,
          ...(id === 'win32-priority-separation' || valueSelect
            ? { value: Number(valueSelect?.value ?? prioritySeparationValue.value) }
            : {}),
        },
        { timeoutMs: status?.requiresAdministrator ? null : undefined },
      );
      if (result?.success !== true) {
        throw new Error(result?.message || 'O backend não confirmou a operação.');
      }
      completed.push(tweakNames[id]);
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      failures.push(`${tweakNames[id]}: ${describeApiFailure(error)}`);
    }
  }
  await refreshWindowsTweakStatuses();
  if (failures.length > 0) {
    const completedMessage = completed.length > 0
      ? ` Confirmados: ${completed.join(', ')}.`
      : '';
    reportResult(
      `${completed.length} ajuste(s) confirmado(s); ${failures.length} falha(s).${completedMessage} Falhas: ${failures.join(' | ')}`,
      true,
    );
    return;
  }
  reportResult(`${completed.length} ajuste(s) confirmado(s), processado(s) individualmente pelo backend.`);
}

applyTweaksButton.addEventListener('click', () => {
  const changes = getChangedTweaks();
  if (changes.length === 0) {
    updateApplyButton();
    return;
  }
  advancedChangeList.replaceChildren();
  changes.forEach((checkbox) => {
    const item = document.createElement('li');
    const id = checkbox.dataset.tweakId;
    const status = windowsTweakStatuses.get(id);
    const reboot = status?.rebootRequired ? translateUiText('(requer reinicialização)') : '';
    const valueSelect = document.querySelector(`[data-value-for="${id}"]`);
    const value = checkbox.checked && (
      id === 'win32-priority-separation' || valueSelect
    )
      ? id === 'win32-priority-separation'
        ? ` para 0x${Number(prioritySeparationValue.value).toString(16).toUpperCase()}`
        : ` para ${Number(valueSelect.value)}`
      : '';
    const action = checkbox.checked ? 'ativar' : 'restaurar o valor original';
    const title = document.createElement('strong');
    title.textContent = `${translateUiText(tweakNames[id])} — ${translateUiText(action)}${value}${reboot}`;
    item.append(title);
    const explanation =
      checkbox.closest('.tweak-item')?.querySelector('.tweak-more > p')?.textContent ||
      checkbox.closest('.tweak-item')?.querySelector('.tweak-copy > p')?.textContent ||
      '';
    const details = document.createElement('p');
    const authorization = status?.requiresAdministrator
      ? ` ${translateUiText('O Windows pode solicitar autorização de Administrador.')}`
      : '';
    details.textContent =
      `${explanation}${authorization} ${translateUiText('Para reverter, desative o ajuste; o K-OPT restaura o estado salvo.')}`;
    item.append(details);
    advancedChangeList.append(item);
  });
  tweakRiskConfirmed.checked = false;
  document.getElementById('confirmAdvanced').disabled = true;
  const sequenceNotice = changes.length > 1
    ? ` ${translateUiText('Os ajustes selecionados serão processados um por vez, em sequência. Cada operação terá backup verificado e pode exigir autorização própria.')}`
    : '';
  document.getElementById('confirmDescription').textContent =
    `${translateUiText('Cada alteração exige confirmação informada. O backend persiste e verifica o backup antes de alterar o sistema.')}${sequenceNotice}`;
  advancedDialog.showModal();
});

tweakRiskConfirmed.addEventListener('change', () => {
  document.getElementById('confirmAdvanced').disabled = !tweakRiskConfirmed.checked;
});

advancedDialog.addEventListener('close', () => {
  if (advancedDialog.returnValue === 'confirm' && tweakRiskConfirmed.checked) {
    void commitTweaks(getChangedTweaks());
  } else {
    renderTweaks();
    reportResult('Operação cancelada; nenhuma alteração foi aplicada.');
  }
});
