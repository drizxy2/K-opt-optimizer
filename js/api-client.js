'use strict';

function reportKoptDiagnosticError(component, error, { code = null, status = 0 } = {}) {
  const webView = window.chrome?.webview;
  if (!webView || typeof webView.postMessage !== 'function') return;

  const allowedErrorTypes = new Set([
    'Error',
    'TypeError',
    'ReferenceError',
    'SyntaxError',
    'RangeError',
    'URIError',
    'EvalError',
    'KoptApiError',
    'DOMException',
    'AbortError',
  ]);
  const errorType = typeof error?.name === 'string' && allowedErrorTypes.has(error.name)
    ? error.name
    : 'Error';
  const safeCode = typeof code === 'string' && /^[A-Z0-9_]{1,64}$/.test(code)
    ? code
    : 'none';
  const safeStatus = Number.isInteger(status) && status >= 100 && status <= 599 ? status : 0;
  const stack = typeof error?.stack === 'string' ? error.stack.split('\n').slice(1) : [];
  const frames = stack
    .map((line) => {
      const match = line.match(/https:\/\/appassets\.kopt\.local\/((?:js\/)?[A-Za-z0-9_.-]+):(\d{1,6}):(\d{1,6})/);
      if (!match) return null;
      const filename = match[1].split('/').pop();
      return `${filename}:${match[2]}:${match[3]}`;
    })
    .filter((frame) => frame !== null)
    .slice(0, 8);

  webView.postMessage({
    action: 'reportDiagnosticError',
    component: component === 'API' ? 'API' : 'Frontend',
    errorType,
    errorCode: safeCode,
    httpStatus: safeStatus,
    frames,
  });
}

window.reportKoptDiagnosticError = reportKoptDiagnosticError;

window.addEventListener('error', (event) => {
  reportKoptDiagnosticError('Frontend', event.error);
});

window.addEventListener('unhandledrejection', (event) => {
  reportKoptDiagnosticError('Frontend', event.reason);
});

if (!window.KOPT_CONFIG) {
  window.KOPT_CONFIG = Object.freeze({
    apiBaseUrl: 'http://127.0.0.1:8787/api/v1',
    apiEnabled: false,
    requestTimeoutMs: 5000,
  });
}

(function initializeKoptApi(global) {
  class KoptApiError extends Error {
    constructor(message, { status = 0, code = 'API_ERROR', details = null } = {}) {
      super(message);
      this.name = 'KoptApiError';
      this.status = status;
      this.code = code;
      this.details = details;
    }
  }

  class KoptApiClient {
    constructor(config = {}) {
      this.enabled = config.apiEnabled === true;
      this.timeoutMs = Number.isFinite(config.requestTimeoutMs)
        ? Math.max(250, config.requestTimeoutMs)
        : 5000;
      this.baseUrl = null;
      this.configurationError = null;
      try {
        this.baseUrl = this.resolveBaseUrl(config.apiBaseUrl || '/api/v1');
      } catch (error) {
        this.configurationError = error instanceof Error ? error.message : 'URL inválida.';
      }
    }

    resolveBaseUrl(baseUrl) {
      const normalized = baseUrl.trim().replace(/\/+$/, '');
      if (!normalized) {
        throw new TypeError('KOPT_CONFIG.apiBaseUrl não pode ser vazio.');
      }
      const parsed = new URL(normalized, global.location.href);
      if (!['http:', 'https:'].includes(parsed.protocol)) {
        throw new TypeError('A API deve usar HTTP ou HTTPS.');
      }
      if (parsed.username || parsed.password || parsed.search || parsed.hash) {
        throw new TypeError('A URL da API não pode conter credenciais, query string ou fragmento.');
      }
      return parsed.href.replace(/\/+$/, '');
    }

    async request(path, { method = 'GET', body, signal, timeoutMs = this.timeoutMs } = {}) {
      if (!this.enabled) {
        throw new KoptApiError('A integração com a API está desativada.', {
          code: 'API_DISABLED',
        });
      }
      if (this.configurationError || !this.baseUrl) {
        const error = new KoptApiError(this.configurationError || 'A URL da API não está configurada.', {
          code: 'INVALID_API_CONFIGURATION',
        });
        reportKoptDiagnosticError('API', error, { code: error.code });
        throw error;
      }
      if (!path.startsWith('/') || path.startsWith('//')) {
        const error = new TypeError('O caminho da API deve ser relativo à versão configurada.');
        reportKoptDiagnosticError('API', error);
        throw error;
      }

      const controller = new AbortController();
      const timeoutId = timeoutMs === null
        ? null
        : global.setTimeout(() => controller.abort(), timeoutMs);
      const abortFromCaller = () => controller.abort(signal.reason);
      if (signal?.aborted) {
        controller.abort(signal.reason);
      } else {
        signal?.addEventListener('abort', abortFromCaller, { once: true });
      }

      try {
        const response = await global.fetch(`${this.baseUrl}${path}`, {
          method,
          headers: {
            Accept: 'application/json',
            ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
          },
          body: body === undefined ? undefined : JSON.stringify(body),
          credentials: 'same-origin',
          signal: controller.signal,
        });
        const responseText = await response.text();
        let payload = null;
        if (responseText) {
          try {
            payload = JSON.parse(responseText);
          } catch {
            throw new KoptApiError('A API retornou uma resposta que não é JSON válido.', {
              status: response.status,
              code: 'INVALID_JSON',
            });
          }
        }
        if (!response.ok) {
          throw new KoptApiError(
            typeof payload?.message === 'string'
              ? payload.message
              : `A API respondeu com HTTP ${response.status}.`,
            {
              status: response.status,
              code: typeof payload?.code === 'string' ? payload.code : 'HTTP_ERROR',
              details: payload?.details ?? null,
            },
          );
        }
        return payload;
      } catch (error) {
        if (error instanceof KoptApiError) {
          if (error.code !== 'REQUEST_ABORTED') {
            reportKoptDiagnosticError('API', error, { code: error.code, status: error.status });
          }
          throw error;
        }
        if (controller.signal.aborted) {
          const requestError = new KoptApiError(
            signal?.aborted ? 'A requisição foi cancelada.' : 'A API excedeu o tempo limite.',
            { code: signal?.aborted ? 'REQUEST_ABORTED' : 'REQUEST_TIMEOUT' },
          );
          if (requestError.code !== 'REQUEST_ABORTED') {
            reportKoptDiagnosticError('API', requestError, { code: requestError.code });
          }
          throw requestError;
        }
        const requestError = new KoptApiError('Não foi possível conectar à API.', {
          code: 'NETWORK_ERROR',
          details: error instanceof Error ? error.message : null,
        });
        reportKoptDiagnosticError('API', requestError, { code: requestError.code });
        throw requestError;
      } finally {
        if (timeoutId !== null) global.clearTimeout(timeoutId);
        signal?.removeEventListener('abort', abortFromCaller);
      }
    }

    getHealth(options) {
      return this.request('/health', options);
    }

    getEulaConsent(options) {
      return this.request('/legal/consent', options);
    }

    acceptEulaConsent(version, options) {
      return this.request('/legal/consent', {
        ...options,
        method: 'POST',
        body: { version },
      });
    }

    getHardware(options) {
      return this.request('/system/hardware', options);
    }

    getTelemetry(options) {
      return this.request('/system/telemetry', options);
    }

    getTimerResolution(options) {
      return this.request('/system/timer-resolution', options);
    }

    setTimerResolution(enabled, options) {
      return this.request('/system/timer-resolution', {
        ...options,
        method: 'PUT',
        body: { enabled },
      });
    }

    getUpgradeAssessment(options) {
      return this.request('/diagnostics/upgrades', options);
    }

    getProcesses(options) {
      return this.request('/system/processes', options);
    }

    getPreferences(options) {
      return this.request('/preferences', options);
    }

    savePreferences(preferences, options) {
      return this.request('/preferences', {
        ...options,
        method: 'PUT',
        body: preferences,
      });
    }

    getTweaks(options) {
      return this.request('/tweaks', options);
    }

    applyTweak(id, payload, options) {
      return this.request(`/tweaks/${encodeURIComponent(id)}`, {
        ...options,
        method: 'POST',
        body: payload,
      });
    }

    getGames(options) {
      return this.request('/games', options);
    }

    addGame(executable, options) {
      return this.request('/games', {
        ...options,
        method: 'POST',
        body: { executable },
      });
    }

    removeGame(executable, options) {
      return this.request(`/games/${encodeURIComponent(executable)}`, {
        ...options,
        method: 'DELETE',
      });
    }

    setGameExecutablePath(executable, path, options) {
      return this.request(`/games/${encodeURIComponent(executable)}/path`, {
        ...options,
        method: 'PUT',
        body: { path },
      });
    }

    getGameExecutableTweaks(executable, options) {
      return this.request(`/games/${encodeURIComponent(executable)}/tweaks`, options);
    }

    applyGameExecutableTweak(executable, id, payload, options) {
      return this.request(`/games/${encodeURIComponent(executable)}/tweaks/${encodeURIComponent(id)}`, {
        ...options,
        method: 'POST',
        body: payload,
      });
    }

    getWhitelist(options) {
      return this.request('/whitelist', options);
    }

    addWhitelistEntry(executable, options) {
      return this.request('/whitelist', {
        ...options,
        method: 'POST',
        body: { executable },
      });
    }

    removeWhitelistEntry(executable, options) {
      return this.request(`/whitelist/${encodeURIComponent(executable)}`, {
        ...options,
        method: 'DELETE',
      });
    }

    getGameSession(options) {
      return this.request('/game-mode/session', options);
    }

    startGameSession(payload, options) {
      return this.request('/game-mode/session', {
        ...options,
        method: 'POST',
        body: payload,
      });
    }

    endGameSession(options) {
      return this.request('/game-mode/session/end', {
        ...options,
        method: 'POST',
        body: {},
      });
    }

  }

  global.KoptApiError = KoptApiError;
  global.koptApi = new KoptApiClient(global.KOPT_CONFIG);
})(window);
