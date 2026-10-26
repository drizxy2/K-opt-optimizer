'use strict';

document.getElementById('openRestoreProtection').addEventListener('click', () => {
  const webView = window.chrome?.webview;
  if (webView && typeof webView.postMessage === 'function') {
    webView.postMessage({ action: 'openSystemProtection' });
    return;
  }

  reportResult(
    'Esta ação abre uma ferramenta do Windows e só funciona no aplicativo desktop K-OPT. Use as instruções desta tela para abri-la manualmente.',
    true,
  );
});

function startKoptApplication() {
  setBackendTelemetryLoading();
  renderTweaks();
  renderLists();
  renderProcesses();
  const initialMonitorState = document.getElementById('monitorState');
  initialMonitorState.textContent = preferences.monitorEnabled ? 'ATIVA' : 'DESATIVADA';
  initialMonitorState.classList.toggle('is-active', preferences.monitorEnabled);
  activateTab('performance');
  updateMetricDisplays();
  void initializeApiIntegration();
}

initializeConsentFlow(startKoptApplication);
