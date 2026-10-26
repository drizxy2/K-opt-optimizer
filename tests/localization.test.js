'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const { formatNumber, languages, setLocale, translate } = require('../js/i18n.js');

const sharedUiTerms = new Set([
  'Performance', 'Tweaks', 'EXPERIMENTAL', 'Thermal throttling', 'Buy me a coffee',
  'Idioma', 'Revisar ajustes', 'Aplicar ajuste', 'SEGURO', 'Hardware identificado', 'Alta',
  'Importar lista', '0 protegidos', 'Proteger', 'Estado', 'RECOMENDADO', 'Confirmar',
  'Cache L3', 'Temperatura CPU', 'Temperatura GPU', 'Processo', 'Pronto.',
  'PID', 'CPU', 'GPU', '—', ',', 'e', '.',
  'system-timer-resolution', 'high-performance-gpu', 'disable-fullscreen-optimizations',
  'visual-effects-performance', 'game-bar-dvr-disable', 'disable-background-apps-hkcu',
  'process-priority-high', 'cpu-affinity-pcores', 'tcp-nodelay', 'mmcss-priority-boost',
  'network-throttling-disable', 'system-responsiveness-gaming', 'working-set-trim-background',
  'background-process-suspend', 'directstorage-bypass-io', 'disable-memory-compression',
  'hibernate-file-disable', 'paged-pool-quota-boost',
  '0x26 (38)', '0x2A (42)',
]);

test('offers 15 unique locales and keeps Brazilian Portuguese as the default', () => {
  assert.equal(languages.length, 15);
  assert.equal(new Set(languages.map(({ code }) => code)).size, 15);
  assert.equal(languages[0].code, 'pt-BR');
  assert.equal(translate('Modo Jogo', 'pt-BR'), 'Modo Jogo');
});

test('translates every static HTML text node in all supported locales', () => {
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  const textNodes = [...html.matchAll(/>([^<>]+)</g)]
    .map(([, text]) => text.replace(/&amp;/g, '&').trim())
    .filter((text) => text && !/^[!iK☕×0-9]+$/.test(text));
  const untranslated = [];

  for (const { code } of languages.slice(1)) {
    for (const source of textNodes) {
      if (sharedUiTerms.has(source) || translate(source, code) !== source) continue;
      untranslated.push(`${code}: ${source}`);
    }
  }

  assert.deepEqual(untranslated, []);
});

test('translates common navigation labels into every supported locale', () => {
  for (const { code } of languages) {
    assert.ok(translate('Modo Jogo', code), `${code} has a game mode label`);
    assert.ok(translate('Hardware & Diagnóstico', code), `${code} has a diagnostics label`);
    assert.ok(translate('Ajustes extras', code), `${code} has an extra settings label`);
    assert.ok(translate('Idioma', code), `${code} has a language selector label`);
  }
});

test('translates all hardware detail labels in every supported locale', () => {
  const i18nSource = fs.readFileSync(path.join(__dirname, '..', 'js', 'i18n.js'), 'utf8');
  const labels = [
    'Ver detalhes',
    'Núcleos físicos',
    'Processadores lógicos',
    'Tipo de memória',
    'Adaptador gráfico',
    'VRAM',
  ];

  for (const { code } of languages.slice(1)) {
    for (const label of labels) {
      assert.ok(translate(label, code), `${code} provides "${label}"`);
    }
  }

  for (const label of labels) {
    const escaped = label.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    const row = i18nSource.split(/\r?\n/).find((line) => new RegExp(`^\\s*\\['${escaped}'[,]`).test(line));
    assert.ok(row, `"${label}" has an i18n row`);
    assert.equal((row.match(/'[^']*'/g) || []).length, languages.length, `"${label}" has all 15 translations`);
  }
});

test('the extra settings panel has no active controls and explains its status', () => {
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  const css = fs.readFileSync(path.join(__dirname, '..', 'style.css'), 'utf8');
  const panel = html.match(/<section[^>]*data-panel="extra-adjustments"[^>]*>([\s\S]*?)<\/section>/)?.[1];
  const hardwarePanelStart = html.indexOf('data-panel="hardware"');
  const extraPanelStart = html.indexOf('data-panel="extra-adjustments"');
  const telemetryGridStart = html.indexOf('<div class="diagnostics-grid" hidden>');
  const restorePanelStart = html.indexOf('data-panel="restore"');

  assert.ok(panel, 'extra settings panel exists');
  assert.ok(hardwarePanelStart >= 0 && extraPanelStart > hardwarePanelStart);
  assert.ok(telemetryGridStart > extraPanelStart, 'telemetry grid is under extra settings');
  assert.ok(restorePanelStart > telemetryGridStart, 'telemetry grid is within the extra settings panel');
  assert.match(panel, /Em desenvolvimento/);
  assert.match(panel, /Recursos opcionais que exigem driver de terceiros e administrador\. Não fazem parte do K-OPT padrão\./);
  assert.doesNotMatch(panel, /<(?:button|input|select|textarea)\b/i);
  assert.match(panel, /<div class="diagnostics-grid" hidden>/);
  assert.match(panel, /id="telemetryTitle">Telemetria &amp; frametime/);
  assert.ok(html.indexOf('id="stutterSummaryTitle">Amostra observada') > telemetryGridStart);
  assert.match(css, /\.diagnostics-grid\[hidden\]\s*\{\s*display:\s*none;/);
  assert.doesNotMatch(html, /data-tab="ring0"|data-panel="ring0"/i);
  assert.doesNotMatch(html, /data-metric="l3"|L3 Hit %|Impacto por processo/i);
});

test('translates the per-game executable picker and file status in every locale', () => {
  const labels = [
    'Selecione um arquivo .exe existente.',
    'Executável encontrado',
    'Executável não encontrado',
    'Não foi possível verificar o executável',
    'Este jogo já está associado a outro arquivo.',
  ];

  for (const { code } of languages.slice(1)) {
    for (const label of labels) {
      assert.notEqual(translate(label, code), label, `${code} translates "${label}"`);
    }
  }
});

test('translates the compact tweak controls and numeric status summary in every locale', () => {
  const statusSummary = '2 ativos · 0 desativados · 1 sem confirmação';
  const statusLabels = ['ativo', 'ativos', 'inativo', 'inativos', 'sem confirmação'];

  for (const { code } of languages.slice(1)) {
    assert.notEqual(translate('Saiba mais', code), 'Saiba mais', `${code} translates the details link`);
    assert.notEqual(translate('Dispensar aviso', code), 'Dispensar aviso', `${code} translates the dismiss button`);
    assert.notEqual(
      translate('Para reverter, desative o ajuste; o K-OPT restaura o estado salvo.', code),
      'Para reverter, desative o ajuste; o K-OPT restaura o estado salvo.',
      `${code} translates the rollback instruction`,
    );
    assert.notEqual(translate(statusSummary, code), statusSummary, `${code} translates the numeric summary`);
    for (const label of statusLabels) {
      assert.notEqual(translate(label, code), label, `${code} translates "${label}"`);
    }
  }
});

test('translates expanded tweak descriptions in every locale', () => {
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  const details = [...html.matchAll(/data-more="([^"]+)"/g)].map(([, source]) => source);

  for (const { code } of languages.slice(1)) {
    for (const source of details) {
      assert.notEqual(translate(source, code), source, `${code} translates "${source}"`);
    }
  }
});

test('translates hardware adapter labels and limitations in every supported locale', () => {
  const hardwareLabels = [
    'Leitura do driver de vídeo',
    'Leitura WMI limitada',
    'Identificada:',
    'GPU não identificada',
    'VRAM indisponível',
    'A GPU usada pelo jogo não foi identificada.',
    'VRAM inconclusiva: valores divergentes no Registro',
  ];

  for (const { code } of languages.slice(1)) {
    for (const source of hardwareLabels) {
      assert.notEqual(translate(source, code), source, `${code} translates ${source}`);
    }
  }
});

test('translates real diagnostics states and limitations in every supported locale', () => {
  const diagnosticsLabels = [
    'Somente leitura. Nenhuma configuração do Windows é alterada nesta aba.',
    'Indisponível',
    'Backend desconectado',
    'Aguardando amostra',
    'Sem fonte de CPU compatível',
    'Sem fonte de sensor compatível',
    'Requer driver Ring 0 (fora do escopo atual)',
    'Sem fonte de GPU compatível',
    'Inicie uma sessão manual',
    'Aguardando eventos de quadros',
    'RTSS/ETW indisponível ou sem permissão',
    'Sem fonte de throttling compatível',
    'Em desenvolvimento',
    'Recursos opcionais que exigem driver de terceiros e administrador. Não fazem parte do K-OPT padrão.',
    'Leitura do Windows indisponível',
    'VRAM não informada pelo driver',
    'Hardware real · somente leitura',
    'Avaliação indisponível',
    'Aguardando conexão com o backend',
  ];

  for (const { code } of languages.slice(1)) {
    for (const source of diagnosticsLabels) {
      assert.notEqual(translate(source, code), source, `${code} translates "${source}"`);
    }
  }
});

test('translates dynamic summaries while preserving interpolated values', () => {
  assert.equal(translate('1 de 2 ativos', 'en'), '1 of 2 active');
  assert.equal(translate('Remover discord.exe da whitelist', 'ja'), 'ホワイトリストから discord.exe を削除');
  assert.equal(translate('Última sessão: valorant.exe — encerrado, duração 12 min.', 'en'), 'Last session: valorant.exe — encerrado, duration 12 min.');
  assert.equal(translate('Última sessão: valorant.exe — encerrado (duração não disponível).', 'de'), 'Letzte Sitzung: valorant.exe — encerrado (Dauer nicht verfügbar).');
  assert.equal(translate('valorant.exe removido da whitelist.', 'ja'), 'ホワイトリストからvalorant.exe を削除しました。');
  assert.equal(
    translate('valorant.exe removido da whitelist e a remoção foi confirmada pelo backend.', 'fr'),
    'valorant.exe supprimé de la liste d’autorisation et suppression confirmée par le backend.',
  );
  assert.equal(translate('Modo de energia — ativar (requer reinicialização)', 'en'), 'Modo de energia — enable (restart required)');
  assert.equal(
    translate('valorant.exe detectado. Afinidade: Todos os processadores lógicos (padrão). Prioridade: Normal (padrão). Estados anteriores registrados para restauração.', 'es'),
    'valorant.exe detectado. Afinidad: Todos los procesadores lógicos (predeterminado). Prioridad: Normal (predeterminada). Estados anteriores registrados para su restauración.',
  );
  assert.equal(
    translate('Aviso após restaurar para valorant.exe (PID 42): API timeout', 'ja'),
    'valorant.exe（PID 42）の復元後の警告: API timeout',
  );
  assert.equal(
    translate('Restauração não confirmada para valorant.exe (PID 42): API timeout', 'fr'),
    'Restauration non confirmée pour valorant.exe (PID 42) : API timeout',
  );
  const interpolatedCases = [
    ['Última sessão: valorant.exe — encerrado, duração 12 min.', ['valorant.exe', '12 min']],
    ['Última sessão: valorant.exe — encerrado (duração não disponível).', ['valorant.exe']],
    ['valorant.exe removido da whitelist.', ['valorant.exe']],
    ['valorant.exe removido da whitelist e a remoção foi confirmada pelo backend.', ['valorant.exe']],
    ['Modo de energia — ativar (requer reinicialização)', ['Modo de energia']],
    ['Aviso após restaurar para valorant.exe (PID 42): API timeout', ['valorant.exe', '42', 'API timeout']],
    ['Restauração não confirmada para valorant.exe (PID 42): API timeout', ['valorant.exe', '42', 'API timeout']],
  ];
  for (const { code } of languages.slice(1)) {
    for (const [source, preservedValues] of interpolatedCases) {
      const translated = translate(source, code);
      assert.notEqual(translated, source, `${code} translates ${source}`);
      for (const value of preservedValues) {
        assert.ok(translated.includes(value), `${code} preserves ${value} in ${source}`);
      }
    }
  }
  assert.equal(translate('1 de 2 ativos', 'unknown'), '1 de 2 ativos');
});

test('translates dynamic error and status templates in every locale', () => {
  const cases = [
    'Não foi possível verificar o aceite no backend (offline). Corrija a conexão e tente novamente.',
    'Endpoint configurado: http://localhost:5100',
    'Não foi possível iniciar a sessão: API timeout',
    'Ação priority confirmada para game.exe: High.',
    'Sessão de game.exe encerrada. Prioridades e estados restaurados.',
  ];

  for (const { code } of languages.slice(1)) {
    for (const source of cases) {
      if (code === 'es' && source === cases[1]) continue;
      assert.notEqual(translate(source, code), source, `${code} translates ${source}`);
    }
  }
  assert.match(translate(cases[1], 'ja'), /http:\/\/localhost:5100/);
  assert.match(translate(cases[2], 'fr'), /API timeout/);
});

test('sets Arabic as the only right-to-left locale and preserves unknown source text', () => {
  assert.equal(languages.filter(({ dir }) => dir === 'rtl').map(({ code }) => code).join(','), 'ar');
  assert.equal(translate('Untranslated source text', 'ja'), 'Untranslated source text');
});

test('formats numbers using the selected locale', () => {
  setLocale('en', false);
  assert.equal(formatNumber(1234.5, { maximumFractionDigits: 1 }), '1,234.5');
  setLocale('pt-BR', false);
  assert.equal(formatNumber(1234.5, { maximumFractionDigits: 1 }), '1.234,5');
});
