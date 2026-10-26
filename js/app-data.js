'use strict';
const STORAGE_KEY = 'kopt-demo-preferences-v1';
const MAX_EXECUTABLE_NAME_LENGTH = 255;
const MAX_TRACKED_ENTRIES = 10000;
const defaultPreferences = {
  whitelist: [],
  games: [],
  gameExecutablePaths: {},
  monitorEnabled: false,
  affinityProfile: 'all',
  gamePriority: 'normal',
  tweaks: {
    'windows-game-mode': false,
    'high-performance-power-plan': false,
    hags: false,
    'telemetry-service-pause': false,
    'advanced-registry-tuning': false,
    'game-bar-dvr-disable': false,
    'disable-background-apps-hkcu': false,
    'visual-effects-performance': false,
    'system-timer-resolution': false,
    'network-throttling-index': false,
    'system-responsiveness': false,
    'mmcss-games-gpu-priority': false,
    'mmcss-games-priority': false,
    'disable-paging-executive': false,
    'power-throttling-off': false,
    'ntfs-disable-last-access-update': false,
    'ntfs-disable-8dot3-name-creation': false,
    'mouse-data-queue-size': false,
    'core-parking-visibility': false,
    'delivery-optimization-download-mode': false,
  },
};
function createDefaultPreferences() {
  return {
    whitelist: [...defaultPreferences.whitelist],
    games: [...defaultPreferences.games],
    gameExecutablePaths: {},
    monitorEnabled: defaultPreferences.monitorEnabled,
    affinityProfile: defaultPreferences.affinityProfile,
    gamePriority: defaultPreferences.gamePriority,
    tweaks: { ...defaultPreferences.tweaks },
  };
}
const tweakNames = {
  'windows-game-mode': 'Modo de Jogo do Windows',
  'high-performance-power-plan': 'Plano de energia: melhor desempenho',
  hags: 'Agendamento de GPU por hardware (HAGS)',
  'win32-priority-separation': 'Escalonamento de CPU do Windows',
  'network-throttling-index': 'Limite de rede do perfil multimídia',
  'system-responsiveness': 'Resposta do perfil multimídia',
  'mmcss-games-gpu-priority': 'GPU Priority da tarefa Games',
  'mmcss-games-priority': 'Priority da tarefa Games',
  'disable-paging-executive': 'Manter partes do kernel na memória',
  'power-throttling-off': 'Desativar economia de energia de processos',
  'ntfs-disable-last-access-update': 'Atualização de último acesso do NTFS',
  'ntfs-disable-8dot3-name-creation': 'Criação de nomes curtos NTFS (8.3)',
  'mouse-data-queue-size': 'Fila de dados de entrada do mouse',
  'core-parking-visibility': 'Exibir opção de Core Parking',
  'delivery-optimization-download-mode': 'Modo de download da Otimização de Entrega',
  'telemetry-service-pause': 'Pausar telemetria do Windows (DiagTrack)',
  'advanced-registry-tuning': 'Ajuste avançado de registro',
  'game-bar-dvr-disable': 'Desativar gravação e captura de jogos',
  'disable-background-apps-hkcu': 'Limitar aplicativos em segundo plano',
  'visual-effects-performance': 'Perfil de melhor desempenho visual',
};
