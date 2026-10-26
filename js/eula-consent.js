'use strict';

const EULA_VERSION = '1.1';
const eulaDialog = document.getElementById('eulaConsentDialog');
const eulaStatus = document.getElementById('eulaConsentStatus');
const eulaAcceptButton = document.getElementById('acceptEula');
const eulaDeclineButton = document.getElementById('declineEula');
const eulaRetryButton = document.getElementById('retryEulaStatus');

function setEulaStatus(message, isError = false) {
  eulaStatus.textContent = message;
  eulaStatus.classList.toggle('is-error', isError);
}

function finishEulaFlow(onAccepted) {
  document.body.dataset.eulaState = 'accepted';
  eulaDialog.close();
  onAccepted();
}

function showDeclinedScreen() {
  const webView = window.chrome?.webview;
  if (webView && typeof webView.postMessage === 'function') {
    webView.postMessage({ action: 'closeApplication' });
  }

  const main = document.createElement('main');
  main.className = 'eula-exit-screen';
  const heading = document.createElement('h1');
  heading.textContent = 'Aplicativo encerrado';
  const message = document.createElement('p');
  message.textContent = 'Os recursos do K-OPT não foram iniciados. Você pode fechar esta janela.';
  main.append(heading, message);
  document.body.dataset.eulaState = 'declined';
  document.body.replaceChildren(main);
}

async function checkEulaConsent(onAccepted) {
  eulaRetryButton.hidden = true;
  eulaAcceptButton.disabled = true;
  setEulaStatus('Verificando o registro de aceitação neste computador…');
  try {
    const status = await window.koptApi.getEulaConsent();
    if (status?.currentVersion !== EULA_VERSION || typeof status.accepted !== 'boolean') {
      throw new TypeError('A API retornou um estado de consentimento inválido.');
    }
    if (status.accepted && status.acceptedVersion === EULA_VERSION) {
      finishEulaFlow(onAccepted);
      return;
    }
    eulaAcceptButton.disabled = false;
    setEulaStatus(`Leia o termo completo e escolha se deseja continuar. Versão ${EULA_VERSION}.`);
  } catch (error) {
    reportKoptDiagnosticError('Frontend', error);
    eulaAcceptButton.disabled = false;
    setEulaStatus(
      `Não foi possível verificar o aceite no backend (${describeApiFailure(error)}). Corrija a conexão e tente novamente.`,
      true,
    );
    eulaRetryButton.hidden = false;
  }
}

function initializeConsentFlow(onAccepted) {
  eulaDialog.addEventListener('cancel', (event) => event.preventDefault());
  eulaDeclineButton.addEventListener('click', showDeclinedScreen);
  eulaRetryButton.addEventListener('click', () => void checkEulaConsent(onAccepted));
  eulaAcceptButton.addEventListener('click', async () => {
    eulaAcceptButton.disabled = true;
    eulaDeclineButton.disabled = true;
    if (!window.koptApi?.enabled) {
      setEulaStatus('Aceite válido apenas nesta sessão. Sem backend, o inventário e as medições reais permanecem indisponíveis.');
      finishEulaFlow(onAccepted);
      return;
    }

    try {
      const status = await window.koptApi.acceptEulaConsent(EULA_VERSION);
      if (status?.accepted !== true ||
          status.currentVersion !== EULA_VERSION ||
          status.acceptedVersion !== EULA_VERSION ||
          typeof status.acceptedAt !== 'string') {
        throw new TypeError('O backend não confirmou o registro da aceitação.');
      }
      finishEulaFlow(onAccepted);
    } catch (error) {
      reportKoptDiagnosticError('Frontend', error);
      eulaAcceptButton.disabled = false;
      eulaDeclineButton.disabled = false;
      setEulaStatus(`Não foi possível salvar a aceitação (${describeApiFailure(error)}). Nenhum recurso foi iniciado.`, true);
    }
  });

  eulaDialog.showModal();
  if (window.koptApi?.enabled) {
    void checkEulaConsent(onAccepted);
  } else {
    eulaAcceptButton.disabled = false;
    setEulaStatus('Backend não conectado: o aceite vale apenas nesta sessão e os dados reais do sistema ficam indisponíveis.');
  }
}
