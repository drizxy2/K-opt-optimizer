'use strict';
function normalizeGameExecutablePaths(value, games) {
  if (value === undefined || value === null) return {};
  if (typeof value !== 'object' || Array.isArray(value)) {
    throw new TypeError('Os caminhos dos executáveis precisam estar em um objeto.');
  }

  const paths = {};
  Object.entries(value).forEach(([rawExecutable, rawPath]) => {
    const executable = rawExecutable.toLowerCase();
    const path = typeof rawPath === 'string' ? rawPath.trim() : '';
    const filename = path.split(/[\\/]/).pop()?.toLowerCase();
    const isAbsoluteWindowsPath = /^[a-z]:[\\/]/i.test(path) || /^\\\\[^\\/]+[\\/][^\\/]+/.test(path);
    if (!games.includes(executable) ||
        !isAbsoluteWindowsPath ||
        filename !== executable ||
        path.length > 32767 ||
        /["\u0000-\u001f]/.test(path)) {
      throw new TypeError(`O caminho associado a ${rawExecutable} é inválido.`);
    }
    paths[executable] = path;
  });
  return paths;
}

function reportResult(message, isError = false) {
  statusElement.textContent = message;
  statusElement.title = message;
  statusContainer.classList.toggle('is-error', isError);
  statusContainer.classList.remove('is-pending');
  if (announcement) announcement.textContent = message;
}

async function checkApiConnection() {
  if (!window.koptApi?.enabled) {
    return false;
  }

  try {
    const health = await window.koptApi.getHealth();
    if (health?.status !== 'ok') {
      throw new Error('A API respondeu, mas o estado de saúde não é "ok".');
    }
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    const message = error instanceof Error ? error.message : 'Erro desconhecido.';
    reportResult(`Não foi possível conectar à API: ${message}`, true);
    return false;
  }
}

function loadPreferences() {
  try {
    const stored = window.localStorage.getItem(STORAGE_KEY);
    if (stored === null) return createDefaultPreferences();

    const parsed = JSON.parse(stored);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new TypeError('O conteúdo salvo não é um objeto válido.');
    }

    const validExecutableList = (value) =>
      Array.isArray(value) &&
      value.length <= MAX_TRACKED_ENTRIES &&
      value.every((item) => typeof item === 'string' &&
        item.length <= MAX_EXECUTABLE_NAME_LENGTH &&
        !item.includes('..') &&
        /^[a-z0-9][a-z0-9._ -]*\.exe$/i.test(item));
    if (
      !validExecutableList(parsed.whitelist) ||
      !validExecutableList(parsed.games) ||
      typeof parsed.monitorEnabled !== 'boolean' ||
      (parsed.affinityProfile !== undefined && !['all', 'physical', 'smt', 'performance'].includes(parsed.affinityProfile)) ||
      (parsed.gamePriority !== undefined && !['normal', 'above', 'high'].includes(parsed.gamePriority)) ||
      !parsed.tweaks ||
      typeof parsed.tweaks !== 'object' ||
      Array.isArray(parsed.tweaks)
    ) {
      throw new TypeError('Os dados salvos não correspondem ao formato esperado.');
    }

    const tweaks = { ...defaultPreferences.tweaks };
    Object.keys(tweaks).forEach((id) => {
      if (typeof parsed.tweaks[id] === 'boolean') tweaks[id] = parsed.tweaks[id];
    });
    if (!Object.hasOwn(parsed.tweaks, 'telemetry-service-pause') &&
        typeof parsed.tweaks['disable-background-services'] === 'boolean') {
      tweaks['telemetry-service-pause'] = parsed.tweaks['disable-background-services'];
    }
    tweaks['advanced-registry-tuning'] = false;
    const games = [...new Set(parsed.games.map((name) => name.toLowerCase()))];
    return {
      whitelist: [...new Set(parsed.whitelist.map((name) => name.toLowerCase()))],
      games,
      gameExecutablePaths: normalizeGameExecutablePaths(parsed.gameExecutablePaths, games),
      monitorEnabled: parsed.monitorEnabled,
      affinityProfile: parsed.affinityProfile === 'performance' ? 'all' : parsed.affinityProfile || 'all',
      gamePriority: parsed.gamePriority || 'normal',
      tweaks,
    };
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    const reason = error instanceof Error ? error.message : 'Erro desconhecido.';
    reportResult(`Preferências locais inválidas ou indisponíveis: ${reason} Os valores padrão foram carregados.`, true);
    return createDefaultPreferences();
  }
}

function writePreferencesCache() {
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(preferences));
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    const reason = error instanceof Error ? error.message : 'Erro desconhecido.';
    reportResult(`Não foi possível salvar preferências neste navegador: ${reason}`, true);
    return false;
  }
}

function describeApiFailure(error) {
  if (error && typeof error.message === 'string' && error.message.trim() !== '') return error.message;
  return 'erro desconhecido.';
}

// O backend devolve os valores normalizados; nada é aplicado na tela sem passar
// por esta validação, e um payload inesperado não substitui as preferências locais.
function parsePreferencesPayload(payload) {
  const validExecutableList = (value) =>
    Array.isArray(value) &&
    value.length <= MAX_TRACKED_ENTRIES &&
    value.every((item) => typeof item === 'string' &&
      item.length <= MAX_EXECUTABLE_NAME_LENGTH &&
      !item.includes('..') &&
      /^[a-z0-9][a-z0-9._ -]*\.exe$/i.test(item));

  if (!payload || typeof payload !== 'object' || Array.isArray(payload)) {
    throw new TypeError('A API retornou preferências em formato inesperado.');
  }
  if (!validExecutableList(payload.whitelist) || !validExecutableList(payload.games)) {
    throw new TypeError('A API retornou listas de executáveis em formato inesperado.');
  }
  if (typeof payload.monitorEnabled !== 'boolean') {
    throw new TypeError('A API retornou monitorEnabled inválido.');
  }
  const games = [...new Set(payload.games.map((name) => name.toLowerCase()))];

  const tweaks = { ...defaultPreferences.tweaks };
  if (payload.tweaks && typeof payload.tweaks === 'object' && !Array.isArray(payload.tweaks)) {
    Object.keys(tweaks).forEach((id) => {
      if (typeof payload.tweaks[id] === 'boolean') tweaks[id] = payload.tweaks[id];
    });
    if (!Object.hasOwn(payload.tweaks, 'telemetry-service-pause') &&
        typeof payload.tweaks['disable-background-services'] === 'boolean') {
      tweaks['telemetry-service-pause'] = payload.tweaks['disable-background-services'];
    }
    tweaks['advanced-registry-tuning'] = false;
  }

  return {
    whitelist: [...new Set(payload.whitelist.map((name) => name.toLowerCase()))],
    games,
    gameExecutablePaths: normalizeGameExecutablePaths(payload.gameExecutablePaths, games),
    monitorEnabled: payload.monitorEnabled,
    affinityProfile: ['all', 'physical', 'smt'].includes(payload.affinityProfile)
      ? payload.affinityProfile
      : 'all',
    gamePriority: ['normal', 'above', 'high'].includes(payload.gamePriority)
      ? payload.gamePriority
      : 'normal',
    tweaks,
  };
}

function syncPreferencesControls() {
  renderTweaks();
  renderLists();
  updateProtectedProcessStates();
  renderProcesses();
  monitorToggle.checked = preferences.monitorEnabled;
  const state = document.getElementById('monitorState');
  state.textContent = preferences.monitorEnabled ? 'ATIVA' : 'DESATIVADA';
  state.classList.toggle('is-active', preferences.monitorEnabled);
  document.getElementById('affinityProfile').value = preferences.affinityProfile;
  document.getElementById('gamePriority').value = preferences.gamePriority;
}

function applyPreferencesPayload(payload) {
  preferences = parsePreferencesPayload(payload);
  syncPreferencesControls();
  return true;
}

function applyTrackedListPayload(kind, payload) {
  const list = kind === 'games' ? payload?.games : payload?.entries;
  if (!Array.isArray(list) ||
      list.length > MAX_TRACKED_ENTRIES ||
      !list.every((item) => typeof item === 'string' &&
        item.length <= MAX_EXECUTABLE_NAME_LENGTH &&
        !item.includes('..') &&
        /^[a-z0-9][a-z0-9._ -]*\.exe$/i.test(item))) {
    reportResult('A API respondeu sem a lista atualizada; recarregue as preferências.', true);
    return false;
  }
  const normalizedList = [...new Set(list.map((item) => item.toLowerCase()))];
  let normalizedPaths = preferences.gameExecutablePaths;
  if (kind === 'games') {
    try {
      normalizedPaths = normalizeGameExecutablePaths(payload.gameExecutablePaths, normalizedList);
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      reportResult(`A API respondeu com caminhos de executáveis inválidos: ${error.message}`, true);
      return false;
    }
  }
  preferences[kind] = normalizedList;
  if (kind === 'games') preferences.gameExecutablePaths = normalizedPaths;
  syncPreferencesControls();
  return true;
}

// Com a API habilitada, o backend é a fonte de verdade: a interface só confirma a
// alteração depois que o servidor aceitou e devolveu o estado atual.
async function savePreferences() {
  if (!window.koptApi?.enabled) return writePreferencesCache();

  try {
    const persisted = await window.koptApi.savePreferences(preferences);
    applyPreferencesPayload(persisted);
    writePreferencesCache();
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`O backend recusou as preferências: ${describeApiFailure(error)} A alteração foi desfeita.`, true);
    return false;
  }
}

async function addTrackedEntry(kind, executable, description) {
  if (preferences[kind].length >= MAX_TRACKED_ENTRIES) {
    reportResult(`A lista atingiu o limite de ${MAX_TRACKED_ENTRIES} entradas.`, true);
    return false;
  }

  if (!window.koptApi?.enabled) {
    preferences[kind].push(executable);
    if (kind === 'whitelist') updateProtectedProcessStates();
    const saved = writePreferencesCache();
    renderLists();
    renderProcesses();
    reportResult(saved
      ? `${executable} adicionado ${description}.`
      : `${executable} adicionado nesta sessão, mas não foi salvo no navegador.`,
    !saved);
    return saved;
  }

  try {
    const payload = kind === 'games'
      ? await window.koptApi.addGame(executable)
      : await window.koptApi.addWhitelistEntry(executable);
    if (applyTrackedListPayload(kind, payload)) {
      writePreferencesCache();
      reportResult(`${executable} adicionado ${description} e persistido pelo backend.`);
    }
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`Não foi possível adicionar ${executable}: ${describeApiFailure(error)}`, true);
    return false;
  }
}

async function importGamesFromText(text) {
  const rawEntries = text.split(/[\r\n,;]+/).map((entry) => entry.trim()).filter(Boolean);
  if (rawEntries.length === 0) {
    reportResult('Cole um ou mais nomes de executáveis para importar.', true);
    return false;
  }

  let games;
  try {
    games = [...new Set(rawEntries.map(normalizeExecutable))];
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`A importação foi cancelada: ${error.message}`, true);
    return false;
  }
  if (games.length > MAX_TRACKED_ENTRIES) {
    reportResult(`A lista excede o limite de ${MAX_TRACKED_ENTRIES} entradas.`, true);
    return false;
  }

  const previousGames = preferences.games;
  preferences.games = games;
  const saved = window.koptApi?.enabled
    ? await savePreferences()
    : writePreferencesCache();
  if (!saved) {
    preferences.games = previousGames;
    syncPreferencesControls();
    return false;
  }

  document.getElementById('gameImportInput').value = '';
  reportResult(`${games.length} executável(is) importado(s)${window.koptApi?.enabled ? ' e persistido(s) no backend' : ' no navegador'}.`);
  return true;
}

async function removeTrackedEntry(kind, executable) {
  const label = kind === 'games' ? 'da lista de jogos' : 'da whitelist';
  if (!window.koptApi?.enabled) {
    const collection = preferences[kind];
    const index = collection.indexOf(executable);
    if (index < 0) return false;
    collection.splice(index, 1);
    if (kind === 'games') delete preferences.gameExecutablePaths[executable];
    if (kind === 'whitelist') updateProtectedProcessStates();
    const saved = writePreferencesCache();
    renderLists();
    renderProcesses();
    reportResult(saved
      ? `${executable} removido ${label}.`
      : `${executable} removido nesta sessão, mas a alteração não foi salva no navegador.`,
    !saved);
    return saved;
  }

  try {
    const payload = kind === 'games'
      ? await window.koptApi.removeGame(executable)
      : await window.koptApi.removeWhitelistEntry(executable);
    if (applyTrackedListPayload(kind, payload)) {
      writePreferencesCache();
      reportResult(`${executable} removido ${label} e a remoção foi confirmada pelo backend.`);
    }
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`Não foi possível remover ${executable}: ${describeApiFailure(error)}`, true);
    return false;
  }
}

async function hydratePreferencesFromBackend(apiConnected) {
  if (!window.koptApi?.enabled || !apiConnected) return false;

  try {
    const payload = await window.koptApi.getPreferences();
    applyPreferencesPayload(payload);
    writePreferencesCache();
    const warning = payload?.storageStatus === 'recovered'
      ? ' O arquivo local estava inválido, foi colocado em quarentena e os padrões foram restaurados.'
      : '';
    reportResult(`Preferências carregadas do backend.${warning}`);
    return true;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`Preferências do backend indisponíveis (${describeApiFailure(error)}). Os dados locais do navegador foram mantidos.`, true);
    return false;
  }
}

async function initializeApiIntegration() {
  const apiConnected = await checkApiConnection();
  await hydratePreferencesFromBackend(apiConnected);
  if (!apiConnected) {
    setBackendTelemetryUnavailable('Backend desconectado');
    setUpgradeAssessmentUnavailable(
      window.KOptI18n.translate('Backend desconectado'),
      'Backend desconectado',
    );
    processInventoryStatus = 'unavailable';
    document.getElementById('processInventoryStatus').textContent =
      'Inventário indisponível · não foi possível conectar ao backend.';
    renderProcesses();
    renderBackendSessionUnavailable(new Error('backend desconectado'));
    monitorToggle.disabled = true;
    document.getElementById('simulateGameStart').disabled = true;
    document.getElementById('endGameSession').disabled = true;
    return;
  }

  // A sessão e as ações de processo são reportadas pelo backend; outros painéis
  // sem fonte compatível permanecem indisponíveis, não simulados.
  processInventoryStatus = 'loading';
  document.getElementById('processInventoryStatus').textContent =
    'Consultando o inventário real de processos do Windows…';
  renderProcesses();
  await Promise.all([
    refreshGameSessionFromBackend(),
    refreshProcessInventory(),
    refreshBackendTelemetry(),
    loadUpgradeAssessment(),
  ]);
  window.setInterval(() => {
    if (!document.hidden) {
      void refreshGameSessionFromBackend();
      void refreshProcessInventory();
    }
  }, 2000);
  window.setInterval(() => {
    if (!document.hidden) {
      void refreshBackendTelemetry();
    }
  }, 1000);
}

function describeSessionEndReason(reason) {
  switch (reason) {
    case 'process_exited': return 'o processo do jogo foi encerrado';
    case 'game_unregistered': return 'o jogo saiu da lista de monitorados';
    case 'monitoring_disabled': return 'o monitoramento foi desativado';
    case 'monitor_stopped': return 'o backend foi encerrado com a sessão aberta';
    case 'manual_end': return 'a sessão foi encerrada manualmente';
    default: return `motivo informado pelo backend: ${reason}`;
  }
}

function formatSessionDuration(seconds) {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds)) return null;
  if (seconds < 60) return `${seconds.toFixed(1).replace('.', ',')} s`;
  const minutes = Math.floor(seconds / 60);
  return `${minutes} min ${Math.round(seconds - minutes * 60)} s`;
}

async function startBackendGameSession() {
  if (!preferences.monitorEnabled) {
    reportResult('Ative o monitoramento antes de iniciar a sessão.', true);
    return;
  }
  try {
    const session = await window.koptApi.startGameSession({
      executable: gameToLaunch.value,
      affinityProfile: preferences.affinityProfile,
      gamePriority: preferences.gamePriority,
    });
    renderBackendSessionState(session);
    reportResult('Sessão solicitada ao backend. O jogo precisa já estar em execução.');
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`Não foi possível iniciar a sessão: ${describeApiFailure(error)}`, true);
  }
}

async function endBackendGameSession() {
  try {
    const session = await window.koptApi.endGameSession();
    renderBackendSessionState(session);
    reportResult('Sessão encerrada; veja o resultado de cada restauração informado pelo backend.');
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    reportResult(`Não foi possível encerrar/restaurar a sessão: ${describeApiFailure(error)}`, true);
  }
}

function setSessionSource(source, text) {
  if (!gameSessionSource) return;
  gameSessionSource.dataset.source = source;
  gameSessionSource.textContent = text;
}

function renderBackendSessionUnavailable(error) {
  setSessionSource('unavailable', `Fonte: backend · estado da sessão indisponível (${describeApiFailure(error)})`);
  const state = document.getElementById('monitorState');
  state.textContent = 'INDISPONÍVEL';
  state.classList.remove('is-active');
  document.getElementById('gameSessionMessage').textContent =
    'O backend não informou o estado da sessão. Nenhuma ação ou restauração foi presumida.';
  activeGame = null;
  backendGameSessionActive = false;
  updateGameModeDiagnostic();
}

function renderBackendSessionState(session) {
  if (!session || typeof session !== 'object' || Array.isArray(session)) {
    renderBackendSessionUnavailable(new TypeError('resposta de sessão em formato inesperado'));
    return;
  }

  const state = document.getElementById('monitorState');
  const parts = [];
  const pollSeconds = Math.max(0, Math.round((session.pollIntervalMs || 0) / 1000));
  backendGameSessionActive = session.status === 'active' && Boolean(session.game);
  activeGame = backendGameSessionActive ? session.game.executable : null;
  document.getElementById('endGameSession').disabled = !backendGameSessionActive;
  renderLists();
  setSessionSource(
    'backend',
    `Fonte: backend · monitoramento ${session.monitoringEnabled ? 'ativo' : 'desativado'} · verificação a cada ${pollSeconds} s`,
  );

  if (session.status === 'active' && session.game) {
    state.textContent = 'EM JOGO';
    state.classList.add('is-active');
    parts.push(`${session.game.executable} em execução (PID ${session.game.pid}) detectado pelo backend.`);
    if (!session.game.startTimeReliable) {
      parts.push('O início não foi observado: o jogo já estava em execução quando o monitor iniciou.');
    }
    if (Array.isArray(session.additionalMatches) && session.additionalMatches.length > 0) {
      parts.push(`Também em execução: ${session.additionalMatches.join(', ')}.`);
    }
    const actions = Array.isArray(session.detailedActions) ? session.detailedActions : [];
    if (actions.length === 0) {
      parts.push('Nenhuma ação de processo foi confirmada.');
    } else {
      actions.forEach((action) => {
        parts.push(action.success
          ? `Ação ${action.actionType} confirmada para ${action.targetProcess}: ${action.appliedValue}.`
          : `Ação ${action.actionType} não aplicada: ${action.errorMessage || 'falha sem detalhe'}`);
      });
    }
    parts.push('As ações se limitam ao processo do jogo; outros processos não são rebaixados.');
  } else if (session.status === 'unavailable') {
    state.textContent = 'INDISPONÍVEL';
    state.classList.remove('is-active');
    const reason = session.lastError?.message ?? 'motivo não informado pelo backend';
    parts.push(`Estado dos processos indisponível: ${reason}`);
    parts.push('Nenhum valor foi estimado.');
  } else if (session.monitoringEnabled !== preferences.monitorEnabled) {
    state.textContent = 'SINCRONIZANDO';
    state.classList.remove('is-active');
    parts.push('A configuração do monitor ainda não foi confirmada pelo backend; aguardando sincronização.');
  } else {
    state.textContent = session.monitoringEnabled ? 'ATIVA' : 'DESATIVADA';
    state.classList.toggle('is-active', Boolean(session.monitoringEnabled));
    parts.push('Nenhum jogo cadastrado está em execução.');
    if (session.lastSession) {
      const duration = formatSessionDuration(session.lastSession.durationSeconds);
      parts.push(
        `Última sessão: ${session.lastSession.executable} — ${describeSessionEndReason(session.lastSession.endReason)}` +
        `${duration ? `, duração ${duration}` : ' (duração não disponível)'}.`,
      );
      if (session.lastSession.visibilityLossDuringSession) {
        parts.push('Houve perda de visibilidade durante a coleta.');
      }
      const restorations = Array.isArray(session.lastSession.restorations)
        ? session.lastSession.restorations
        : [];
      if (restorations.length > 0) {
        const confirmed = restorations.filter((item) => item.confirmed).length;
        parts.push(`Restauração confirmada em ${confirmed} de ${restorations.length} estado(s).`);
        restorations.filter((item) => item.errorMessage).forEach((item) => {
          parts.push(`${item.confirmed ? 'Aviso após restaurar' : 'Restauração não confirmada'} para ${item.targetProcess} (PID ${item.pid}): ${item.errorMessage}`);
        });
      } else {
        parts.push('O backend não registrou estados de processo que exigissem restauração.');
      }
    }
  }

  if (!session.processStateKnown && session.status !== 'unavailable') {
    parts.push('O estado atual dos processos não pôde ser confirmado.');
  }

  const sessionMessage = document.getElementById('gameSessionMessage');
  sessionMessage.replaceChildren(...parts.flatMap((part, index) => {
    const sentence = document.createElement('span');
    sentence.textContent = part;
    return index < parts.length - 1
      ? [sentence, document.createTextNode(' ')]
      : [sentence];
  }));
  updateGameModeDiagnostic();
}

async function refreshGameSessionFromBackend() {
  if (!backendDetectionMode) return;

  try {
    const session = await window.koptApi.getGameSession();
    renderBackendSessionState(session);
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    renderBackendSessionUnavailable(error);
  }
}

preferences = loadPreferences();
