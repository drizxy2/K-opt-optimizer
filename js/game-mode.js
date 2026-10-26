'use strict';
function createRemoveButton(kind, value) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'remove-item';
  button.textContent = 'Remover';
  button.setAttribute('aria-label', `Remover ${value} ${kind === 'game' ? 'da lista de jogos' : 'da whitelist'}`);
  button.addEventListener('click', () => {
    if (kind === 'game' && activeGame === value) {
      reportResult('Encerre a sessão antes de remover esse jogo.', true);
      return;
    }
    void removeTrackedEntry(kind === 'game' ? 'games' : 'whitelist', value);
  });
  return button;
}

function renderEditableList(element, values, kind, emptyText) {
  element.replaceChildren();
  if (values.length === 0) {
    const empty = document.createElement('li');
    empty.textContent = emptyText;
    element.append(empty);
    return;
  }
  values.forEach((value) => {
    const item = document.createElement('li');
    const name = document.createElement('span');
    name.textContent = value;
    item.append(name, createRemoveButton(kind, value));
    element.append(item);
  });
}

function renderLists() {
  renderEditableList(document.getElementById('gameList'), preferences.games, 'game', 'Nenhum jogo cadastrado.');
  renderEditableList(document.getElementById('whitelistList'), preferences.whitelist, 'whitelist', 'Nenhum aplicativo protegido.');
  document.getElementById('whitelistCount').textContent = `${preferences.whitelist.length} protegido(s)`;
  gameToLaunch.replaceChildren();
  if (preferences.games.length === 0) {
    const option = document.createElement('option');
    option.value = '';
    option.textContent = 'Cadastre um jogo primeiro';
    gameToLaunch.append(option);
  } else {
    preferences.games.forEach((game) => {
      const option = document.createElement('option');
      option.value = game;
      option.textContent = game;
      gameToLaunch.append(option);
    });
  }
  gameToLaunch.disabled = !backendDetectionMode || preferences.games.length === 0 ||
    Boolean(activeGame) || backendGameSessionActive;
  document.getElementById('simulateGameStart').disabled =
    !backendDetectionMode || preferences.games.length === 0 || Boolean(activeGame) ||
    backendGameSessionActive || !preferences.monitorEnabled;
  document.getElementById('affinityProfile').disabled = Boolean(activeGame) || backendGameSessionActive;
  document.getElementById('gamePriority').disabled = Boolean(activeGame) || backendGameSessionActive;
}

function normalizeExecutable(input) {
  const value = input.trim().toLowerCase();
  if (value.length > MAX_EXECUTABLE_NAME_LENGTH) {
    throw new TypeError(`O nome do executável pode ter no máximo ${MAX_EXECUTABLE_NAME_LENGTH} caracteres.`);
  }
  if (value.includes('..') || !/^[a-z0-9][a-z0-9._ -]*\.exe$/i.test(value)) {
    throw new TypeError('Use somente o nome do executável, terminado em .exe.');
  }
  return value;
}

function handleListSubmit(formId, inputId, key, description) {
  const form = document.getElementById(formId);
  const input = document.getElementById(inputId);
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    let executable;
    try {
      executable = normalizeExecutable(input.value);
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      reportResult(error.message, true);
      input.focus();
      return;
    }
    if (preferences[key].includes(executable)) {
      reportResult(`${executable} já está cadastrado${key === 'games' ? ' na lista de jogos' : ' na whitelist'}.`, true);
      input.focus();
      return;
    }
    input.value = '';
    void addTrackedEntry(key, executable, description);
  });
}

function updateProtectedProcessStates() {
}

function getProcessExecutableName(processName) {
  const normalized = processName.toLowerCase();
  return normalized.endsWith('.exe') ? normalized : `${normalized}.exe`;
}

function renderProcesses() {
  processTableBody.replaceChildren();
  if (!backendDetectionMode) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.textContent = 'Inventário real indisponível sem conexão com o backend do Windows.';
    row.append(cell);
    processTableBody.append(row);
    return;
  }
  if (processInventoryStatus !== 'available') {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.textContent = processInventoryStatus === 'unavailable'
      ? 'Inventário indisponível; nenhum processo foi presumido.'
      : 'Carregando o inventário real do Windows…';
    row.append(cell);
    processTableBody.append(row);
    return;
  }
  const items = processInventory;
  if (items.length === 0) {
    const row = document.createElement('tr');
    const cell = document.createElement('td');
    cell.colSpan = 7;
    cell.textContent = 'Nenhum processo pôde ser exibido neste snapshot.';
    row.append(cell);
    processTableBody.append(row);
    return;
  }
  items.forEach((process) => {
    const executableName = getProcessExecutableName(process.name);
    const row = document.createElement('tr');
    const nameCell = document.createElement('td');
    const pidCell = document.createElement('td');
    const cpuCell = document.createElement('td');
    const memoryCell = document.createElement('td');
    const priorityCell = document.createElement('td');
    const stateCell = document.createElement('td');
    const actionCell = document.createElement('td');
    nameCell.textContent = process.name;
    if (preferences.whitelist.includes(executableName)) {
      stateCell.textContent = 'Protegido';
      stateCell.className = 'process-state-protected';
    } else {
      stateCell.textContent = 'Em execução · somente leitura';
      stateCell.className = 'process-state-running';
    }
    pidCell.textContent = process.pid ?? '—';
    cpuCell.textContent = Number.isFinite(process.cpuUsagePercent)
      ? `${window.KOptI18n.formatNumber(process.cpuUsagePercent, { minimumFractionDigits: 1, maximumFractionDigits: 1 })}%`
      : 'Aguardando amostra';
    memoryCell.textContent = Number.isFinite(process.memoryWorkingSetBytes)
      ? `${window.KOptI18n.formatNumber(process.memoryWorkingSetBytes / 1024 ** 2, { maximumFractionDigits: 1 })} MiB`
      : '—';
    priorityCell.textContent = process.priorityClass || '—';
    if (backendDetectionMode) {
      const actions = document.createElement('div');
      actions.className = 'process-actions';
      if (!preferences.whitelist.includes(executableName)) {
        const whitelistButton = document.createElement('button');
        whitelistButton.type = 'button';
        whitelistButton.className = 'button button-secondary';
        whitelistButton.textContent = 'Adicionar à whitelist';
        whitelistButton.addEventListener('click', () => {
          void addTrackedEntry('whitelist', executableName, 'à whitelist');
        });
        actions.append(whitelistButton);
      }
      if (!preferences.games.includes(executableName)) {
        const gameButton = document.createElement('button');
        gameButton.type = 'button';
        gameButton.className = 'button button-secondary';
        gameButton.textContent = 'Cadastrar jogo';
        gameButton.addEventListener('click', () => {
          void addTrackedEntry('games', executableName, 'à lista de jogos');
        });
        actions.append(gameButton);
      }
      actionCell.append(actions.childElementCount ? actions : document.createTextNode('Cadastrado'));
    } else {
      actionCell.textContent = preferences.whitelist.includes(executableName) ? 'Protegido' : '—';
    }
    row.append(nameCell, pidCell, cpuCell, memoryCell, priorityCell, stateCell, actionCell);
    processTableBody.append(row);
  });
}

async function refreshProcessInventory() {
  if (!backendDetectionMode) return;
  try {
    const response = await window.koptApi.getProcesses();
    if (response?.dataSource !== 'windows_process_snapshot' || !Array.isArray(response.processes)) {
      throw new TypeError('A API retornou um inventário de processos inesperado.');
    }
    processInventory = response.processes.filter((process) =>
      Number.isInteger(process.pid) &&
      typeof process.name === 'string' &&
      Number.isFinite(process.memoryWorkingSetBytes));
    processInventoryStatus = 'available';
    const skipped = Number.isInteger(response.skippedProcessCount) ? response.skippedProcessCount : 0;
    document.getElementById('processInventoryStatus').textContent =
      `Fonte: Windows · ${processInventory.length} processo(s) lido(s), ${skipped} inacessível(is). CPU pode aguardar a próxima amostra.`;
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    processInventory = [];
    processInventoryStatus = 'unavailable';
    document.getElementById('processInventoryStatus').textContent =
      `Fonte: Windows indisponível · ${describeApiFailure(error)}`;
  }
  renderProcesses();
}

const refreshProcessInventoryButton = document.getElementById('refreshProcessInventory');
refreshProcessInventoryButton.addEventListener('click', async () => {
  if (!backendDetectionMode) {
    reportResult('O inventário real requer conexão com o backend.', true);
    return;
  }
  refreshProcessInventoryButton.disabled = true;
  processInventoryStatus = 'loading';
  document.getElementById('processInventoryStatus').textContent =
    'Atualizando o snapshot real de processos…';
  renderProcesses();
  try {
    await refreshProcessInventory();
  } finally {
    refreshProcessInventoryButton.disabled = false;
  }
});

monitorToggle.checked = preferences.monitorEnabled;
document.getElementById('affinityProfile').value = preferences.affinityProfile;
document.getElementById('gamePriority').value = preferences.gamePriority;
[['affinityProfile', 'affinityProfile'], ['gamePriority', 'gamePriority']].forEach(([elementId, preferenceKey]) => {
  const select = document.getElementById(elementId);
  select.addEventListener('change', async () => {
    const previous = preferences[preferenceKey];
    preferences[preferenceKey] = select.value;
    if (!await savePreferences()) {
      preferences[preferenceKey] = previous;
      select.value = previous;
      return;
    }
    reportResult(window.koptApi?.enabled
      ? `${select.labels[0].textContent.trim()} atualizado e persistido pelo backend.`
      : `${select.labels[0].textContent.trim()} atualizado.`);
  });
});
monitorToggle.addEventListener('change', async () => {
  preferences.monitorEnabled = monitorToggle.checked;
  if (!await savePreferences()) {
    monitorToggle.checked = !monitorToggle.checked;
    preferences.monitorEnabled = monitorToggle.checked;
    return;
  }
  const state = document.getElementById('monitorState');
  state.textContent = monitorToggle.checked ? 'ATIVA' : 'DESATIVADA';
  state.classList.toggle('is-active', monitorToggle.checked);
  if (backendDetectionMode) void refreshGameSessionFromBackend();
  reportResult(monitorToggle.checked
    ? 'Monitoramento ativado.'
    : 'Monitoramento desativado.');
});
document.getElementById('simulateGameStart').addEventListener('click', () => {
  if (backendDetectionMode) {
    void startBackendGameSession();
    return;
  }
  reportResult('Início de sessão indisponível: o backend do Windows não está conectado.', true);
});
document.getElementById('endGameSession').addEventListener('click', () => {
  if (backendDetectionMode) {
    void endBackendGameSession();
  }
});
document.getElementById('gameImportForm').addEventListener('submit', (event) => {
  event.preventDefault();
  void importGamesFromText(document.getElementById('gameImportInput').value);
});
handleListSubmit('gameForm', 'gameInput', 'games', 'à lista de jogos');
handleListSubmit('whitelistForm', 'whitelistInput', 'whitelist', 'à whitelist');
