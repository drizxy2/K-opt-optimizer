# K-OPT — protótipo e integração futura

## Workspace e destino dos releases

A base de trabalho e o repositório Git do código-fonte ficam em
`D:\APPS\git`. Todo novo pacote de distribuição deve ser salvo fora do histórico
Git, sob `D:\APPS\git\releases` (diretório ignorado pelo `.gitignore`). Os
artefatos históricos que foram copiados do antigo `dist` estão preservados em
`D:\APPS\git\releases\K-OPT`; essa subpasta é arquivo histórico, não o destino
padrão de novas publicações.

O pacote de teste mais recente usa a versão-base `1.1.0`, build 01, em
`D:\APPS\git\releases\K-OPT\test\1.1.0 - build 01 - Tweaks e layout responsivo.zip`.
Ele inclui os incrementos do fluxo e do layout responsivo da aba Tweaks. O
build 00, `1.1.0 - build 00 - MSI isolado`, é o portátil extraído do MSI
isolado. São pacotes locais de teste, não publicações públicas. A
última distribuição com publicação pública documentada é `0.1.1 alpha`, no
GitHub. Os MSI `1.0.8`, `1.0.9` e `1.1.0-test` estão identificados no índice
como artefatos privados/de teste, não como releases públicos; a publicação
externa dos MSI `1.0.6` e `1.0.7` não está confirmada nesta documentação.

O script `scripts\publish-win-x64.cmd` grava saídas em
`D:\APPS\git\releases`: pacotes portáteis padrão na raiz, MSI versionados em
`releases\<versão>\` e pacotes de teste (ZIPs, pastas e MSI isolado) em
`releases\K-OPT\test\`. Não use `dist` como destino de novos pacotes.

## Cliente HTTP e contrato REST v1

O front-end possui um cliente HTTP central (`window.koptApi`) e uma verificação
de conectividade `GET /health`, definidos em `js/api-client.js`. A configuração
pública (`window.KOPT_CONFIG`) também fica nesse arquivo, carregado primeiro
por `index.html`. A integração é desativada por
padrão; com `apiEnabled: false`, nenhuma requisição é feita e as métricas e o
inventário real ficam indisponíveis, sem fallback demonstrativo. Quando
habilitada, a interface consulta o health check, carrega/salva preferências e
listas, exibe inventário de processos do Windows, monitora a sessão manual de
jogo e mostra telemetria somente quando há uma fonte compatível. Frametime usa
RTSS Shared Memory V2 como fonte primária e eventos ETW/PresentMon como fallback.
HAGS pode ser configurado/restaurado pelo fluxo elevado do host, com UAC e
backup persistido. O DiagTrack tem operação limitada ao serviço fixo, via APIs
do SCM e UAC, com restauração do estado capturado; isso não desativa toda a
telemetria do Windows. Não existe driver Ring 0; leituras de PMU por processo
continuam indisponíveis.

## Host desktop WPF/WebView2

O wrapper Windows fica em `desktop/KOpt.Desktop`. Execute em Windows com
`dotnet run --project .\desktop\KOpt.Desktop\KOpt.Desktop.csproj`. O host copia
os arquivos do front-end para a pasta `web` e o backend para `backend` junto aos
artefatos de build. Na inicialização, escolhe uma porta loopback disponível,
inicia `KOpt.Api.exe` como processo filho, espera `GET /health` e injeta a URL
da API na página antes dos scripts do front-end. O backend continua limitado a
`127.0.0.1`.

O WebView2 carrega a interface pelo mapeamento virtual fixo
`https://appassets.kopt.local`; navegações para origens externas são canceladas.
O backend permite essa origem exata em CORS e permite as origens de servidor
local de desenvolvimento somente quando executado em ambiente Development. O
runtime Evergreen do WebView2 precisa estar instalado. Os projetos usam o SDK
estável .NET 10; o perfil Windows x64 publica o host e o backend como aplicações
self-contained, incluindo o runtime .NET.

Ao fechar o host, ele envia `POST /api/v1/host/shutdown` com um token aleatório
temporário mantido apenas nos ambientes dos dois processos (não é injetado na
página), aguarda o encerramento normal do backend e só então encerra a janela.
Se o prazo expirar, termina a árvore do processo como fallback. Sem token
configurado, a rota responde 404. A ação IPC `closeApplication` só é aceita
para a origem exata do conteúdo local e após validar tamanho, formato JSON e
tipo/valor de `action`; o contrato rejeita propriedades extras ou duplicadas e
payloads brutos não são registrados. A validação de origem e mensagem é coberta
por `dotnet test .\desktop\KOpt.Desktop.Tests\KOpt.Desktop.Tests.csproj`.

O host usa barra de título personalizada WPF. A publicação Release inclui o
host, o backend sidecar, os assets e `WebView2Loader`; Native AOT não foi
habilitado.

Para gerar a publicação protegida e o ZIP portátil self-contained Windows x64
a partir da raiz:

```powershell
.\scripts\publish-win-x64.cmd
```

O perfil gera o host em
`desktop\KOpt.Desktop\bin\Release\net10.0-windows\win-x64\publish`; o script
publica o backend separadamente em sua subpasta `backend`, empacota a saída em
`releases\kopt-win-x64.zip` e verifica arquivos essenciais dos dois executáveis.
Para gerar um pacote privado de diagnóstico, com logs locais do host e do
backend, use `.\scripts\publish-win-x64.cmd debug`; o resultado é
`releases\kopt-win-x64-debug.zip`. Ele é uma compilação Release com símbolos PDB,
não uma sessão de depuração conectada. O host mantém até 256 eventos técnicos
da sessão em memória e não cria arquivo na inicialização. No primeiro erro
capturado no frontend/host, ou aviso/erro do backend, cria um log exclusivo
daquela execução em `%LOCALAPPDATA%\KOpt\logs` e continua registrando eventos
técnicos até o fechamento do app. Uma nova inicialização começa sem o modo
detalhado e sem reaproveitar o buffer anterior. O arquivo contém versão,
horários, componente/categoria, nível, códigos de erro, tipos de exceção,
modelos estáticos das mensagens de log (sem valores substituídos) e nomes de
métodos K-OPT nas pilhas; mensagens de exceção, dados de requisições,
cabeçalhos, caminhos do Windows, nomes/PIDs de processos, tokens e variáveis de
ambiente não são gravados. Os arquivos ficam locais e não são enviados
automaticamente. Ainda assim, revise o conteúdo antes de compartilhar e envie
somente em privado a testadores autorizados.
O pacote de teste inclui `INSTRUCOES-TESTE.txt` e
`MODELO-RELATORIO-TESTE.txt` para orientar o testador e registrar resultados.
Para gerar o build 01 de teste externo, use
`.\scripts\publish-win-x64.cmd test`; os resultados são
`releases\K-OPT\test\1.1.0 - build 01 - Tweaks e layout responsivo` e o ZIP
correspondente. O ZIP/pasta do build 00 preserva o payload anterior extraído
do MSI. Esse artefato é um pacote
portátil para teste, sem ofuscação e sem instalador; ele não substitui o MSI de
distribuição.

Nos pacotes Release e MSI, `scripts\build-release-assets.mjs` usa Terser para
minificar os scripts JavaScript, removendo comentários e sem gerar source maps.
`scripts\obfuscate-release.ps1` usa Obfuscar 2.2.50 para renomear símbolos
privados de `KOpt.Desktop.dll` e remove arquivos PDB do estágio de distribuição.
A configuração pública injetada no WebView2 é serializada a partir de um
dicionário, não de um tipo anônimo, para não depender de nomes de parâmetros
de construtor em metadados ofuscados. O serializador de reflexão do .NET pode
validar esses nomes mesmo ao serializar; a falha impedia o host de concluir a
inicialização no pacote ofuscado.
`KOpt.Api.dll` permanece sem ofuscação: os handlers Minimal API dependem dos
nomes de parâmetros mantidos por reflexão, e a transformação desses metadados
faz o backend falhar ao criar as rotas. O código-fonte do repositório continua
legível; essas transformações apenas dificultam a leitura casual de parte dos
artefatos e não impedem engenharia reversa, protegem segredos ou substituem
validação/autorização no backend.

Para gerar o MSI Windows x64, que inclui os binários self-contained, backend e
assets Release protegidos:

```powershell
.\scripts\publish-win-x64.cmd msi
```

Com a versão padrão `1.0.7`, o resultado é
`releases\1.0.7\KOpt-Setup-x64.msi`. A linha independente `K-OPT 1.x`
oferece escopo por usuário (`%LOCALAPPDATA%\Apps\K-OPT 1.x`) ou por computador
(`Program Files\K-OPT 1.x`); instalar para todos os usuários exige privilégios
de administrador. Ela usa um `UpgradeCode`, diretório de instalação, atalhos e
marcadores de Registro próprios, portanto pode ser instalada sem a 1.0.6 e não
a remove nem a substitui. Versões futuras dentro da linha 1.x devem manter esse
`UpgradeCode` e diretório para atualizarem entre si; uma nova linha principal
deve receber outra identidade de instalação. O WebView2 Evergreen Runtime não
é embutido e precisa estar instalado; se estiver ausente, o host mostra
instruções antes de iniciar o backend. Os dados de preferências, consentimento
e estado continuam compartilhados no perfil do usuário em `%LOCALAPPDATA%\KOpt`;
ficam fora dos componentes do MSI e não são removidos pela desinstalação. Para
mudar o escopo de uma instalação existente, desinstale-a antes.

O MSI usa WiX 7 e inclui o texto de licença proprietário do projeto, mas ainda
não tem assinatura Authenticode. Para uma atualização, defina e confirme a
versão MSI antes de publicar. O padrão do script ainda é o legado `1.0.7`, que
não representa o último pacote de teste nem uma decisão da próxima versão
pública. Defina `KOPT_PRODUCT_VERSION`; o MSI será colocado na subpasta de mesmo
nome, por exemplo:

```powershell
$env:KOPT_PRODUCT_VERSION = '1.0.8'
.\scripts\publish-win-x64.cmd msi
```

Revisão jurídica da licença do produto e das dependências, assinatura digital,
instalação/atualização em máquina limpa e teste do MSI em computador externo
continuam pendentes. O runtime Evergreen do WebView2 também é um pré-requisito
externo.

O ZIP foi regenerado em 2026-10-09 após as alterações da interface e seu
`web/index.html` foi conferido por SHA-256 contra o arquivo-fonte atual. Isso
valida o conteúdo empacotado, mas não substitui o teste de execução em outro
PC. O executável não está assinado; compartilhar somente com testadores
autorizados conforme a licença proprietária.

Validação da migração para .NET 10: `dotnet test .\backend\KOpt.sln` passou
com 116 testes da API e 28 testes do host; um teste Windows opt-in foi
ignorado. A publicação self-contained do host e do backend também foi gerada
e os arquivos essenciais foram verificados pelo script. O aplicativo publicado
ainda precisa de smoke test em uma máquina sem runtime .NET instalado.

Para habilitar a integração durante o desenvolvimento, ajuste
`window.KOPT_CONFIG` em `js/api-client.js`:

```js
window.KOPT_CONFIG = Object.freeze({
  apiBaseUrl: 'http://127.0.0.1:8787/api/v1',
  apiEnabled: true,
  requestTimeoutMs: 5000,
});
```

Sirva o front-end por HTTP(S), não por `file://`; para uma origem diferente,
configure CORS restrito à origem do front-end. Em produção, prefira uma URL
HTTPS e um reverse proxy de mesma origem. Não armazene tokens em JavaScript,
`localStorage` ou neste arquivo de configuração. O cliente usa `fetch`, JSON,
timeout cancelável, erros tipados, `credentials: 'same-origin'` e não envia
credenciais entre origens. A configuração deve ser pública e não pode conter
segredos.

`window.koptApi` expõe os métodos abaixo. “Ligado à interface” indica se a
interface já usa a rota quando a integração está habilitada:

| Método do cliente | HTTP | Rota | Estado |
| --- | --- | --- | --- |
| `getHealth()` | GET | `/health` | Ligado |
| `getEulaConsent()` / `acceptEulaConsent(version)` | GET / POST | `/legal/consent` | Ligado; registro local por conta do Windows que executa o backend |
| `getHardware()` | GET | `/system/hardware` | Cliente disponível; UI recebe hardware em `/diagnostics/upgrades` |
| `getTelemetry()` | GET | `/system/telemetry` | Ligado; CPU/frametime/GPU via PDH e, em NVIDIA compatível, temperatura/throttling via NVAPI; sensores sem fonte permanecem indisponíveis |
| `getTimerResolution()` / `setTimerResolution(enabled)` | GET / PUT | `/system/timer-resolution` | Consulta/controla a solicitação mantida pelo serviço Windows K-OPT; 503 se o serviço não estiver instalado ou disponível |
| `getUpgradeAssessment()` | GET | `/diagnostics/upgrades` | Ligado; sem recomendações quando faltam evidências |
| `getProcesses()` | GET | `/system/processes` | Ligado; snapshot real somente leitura (`dataSource: "windows_process_snapshot"`), CPU nula até completar a primeira amostra |
| `getPreferences()` / `savePreferences(data)` | GET / PUT | `/preferences` | Ligado |
| `getTweaks()` / `applyTweak(id, data)` | GET / POST | `/tweaks`, `/tweaks/{id}` | Ligado; fail-closed quando indisponível |
| `getGames()` / `addGame(name)` / `removeGame(name)` | GET / POST / DELETE | `/games`, `/games/{name}` | Ligado |
| `setGameExecutablePath(name, path)` / `getGameExecutableTweaks(name)` / `applyGameExecutableTweak(name, id, data)` | PUT / GET / POST | `/games/{name}/path`, `/games/{name}/tweaks`, `/games/{name}/tweaks/{id}` | Ligado; ajustes limitados ao caminho associado e com backup persistente |
| `getWhitelist()` / `addWhitelistEntry(name)` / `removeWhitelistEntry(name)` | GET / POST / DELETE | `/whitelist`, `/whitelist/{name}` | Ligado |
| `getGameSession()` | GET | `/game-mode/session` | Ligado (detecção real e estado de ações) |
| `startGameSession(data)` / `endGameSession()` | POST | `/game-mode/session`, `/game-mode/session/end` | Ligado (alterações limitadas ao jogo e restauração verificada) |

### Aceitação do termo de uso

Antes de liberar recursos, a interface consulta `GET /legal/consent`. O backend
mantém o arquivo `%LOCALAPPDATA%\KOpt\eula-consent.json` no perfil Windows sob
o qual está sendo executado. A resposta informa a versão vigente e a versão/data
da aceitação registrada:

```json
{
  "accepted": false,
  "currentVersion": "1.0",
  "acceptedVersion": null,
  "acceptedAt": null
}
```

`POST /legal/consent` recebe `{"version":"1.0"}` e grava a aceitação com horário
UTC em substituição atômica do arquivo. Uma versão divergente é rejeitada com
`400 VALIDATION_ERROR`. Quando o arquivo ainda não existe, ou contém uma versão
anterior, o usuário precisa aceitar novamente. Falhas ao ler ou gravar o
registro bloqueiam o uso dos recursos e retornam erro; não há aceite de
substituição no navegador.

Todos os endpoints de recursos sob `/api/v1` exigem a aceitação da versão atual
e retornam `403 EULA_CONSENT_REQUIRED` se ela estiver ausente ou vencida. Antes
do aceite, os únicos endpoints sem credencial de host são o health check e as
duas rotas de consentimento. A rota interna de encerramento do host exige um
token aleatório por processo e responde 404 se ele não estiver configurado ou
não corresponder.
O backend roda sob uma conta Windows; assim, o registro é por perfil da conta
que executa o processo do backend, não uma identificação independente do
navegador/cliente.

Com `apiEnabled: false`, a interface permanece em simulação, apresenta o termo
e permite continuar somente durante a sessão atual. Esse modo não grava um
consentimento persistente e não habilita operações reais. Com a API ligada,
qualquer indisponibilidade ao verificar ou salvar o aceite mantém a interface
bloqueada; a recusa encerra a interface e não inicia recursos. No host desktop,
a mensagem `closeApplication` validada fecha a janela e aciona o encerramento
do backend; no navegador, é exibida uma tela de encerramento.

### Formatos e erros

Todas as respostas bem-sucedidas devem ser JSON. O health check espera
`{ "status": "ok", "version": "v1" }`. Recursos devem retornar os objetos
JSON documentados pelo backend; por exemplo, telemetria:

```json
{
  "capturedAt": "2026-09-29T04:51:00Z",
  "cpu": {
    "usagePercent": null,
    "usageUnit": "%",
    "usageStatus": "warming_up",
    "temperatureCelsius": null,
    "temperatureUnit": "°C",
    "temperatureStatus": "unavailable"
  },
  "gpu": {
    "usagePercent": null,
    "usageUnit": "%",
    "temperatureCelsius": null,
    "temperatureUnit": "°C",
    "vramUsedBytes": null,
    "vramUnit": "bytes",
    "status": "warming_up",
    "usageStatus": "warming_up",
    "temperatureStatus": "unavailable",
    "vramStatus": "warming_up",
    "source": "none",
    "temperatureSource": "none",
    "thermalThrottlingDetected": null,
    "thermalThrottlingStatus": "unavailable",
    "thermalThrottlingSource": "none"
  },
  "frametime": {
    "averageMs": null,
    "p95Ms": null,
    "unit": "ms",
    "samplesMs": [],
    "status": "no_active_session"
  }
}
```

The telemetry endpoint returns the latest sample. CPU sampling runs at a
one-second interval while a consumer is active. After five seconds without
requests, sampling pauses and the service waits for activity or its slower
idle check. A request arriving while idle immediately wakes the sampler and
resets the CPU reading to `warming_up` with a null percentage. The first sample
establishes a baseline; a later sample can report `available` with a measured
percentage. If collection fails, the service reports `unavailable` and waits
for the regular sampling interval before retrying. CPU usage is measured with
`GetSystemTimes` on Windows. GPU engine activity and dedicated memory usage are
read from the Windows `GPU Engine` and `GPU Adapter Memory` performance counter
sets through PDH. A source installed with the NVIDIA driver may also provide GPU
core temperature and thermal-protection state through the read-only NVAPI
functions `NvAPI_GPU_GetThermalSettings` and
`NvAPI_GPU_GetPerfDecreaseInfo`; the backend loads `nvapi64.dll` only from the
Windows system directory and does not bundle or install it.
`usageStatus`, `vramStatus`, `temperatureStatus`, and
`thermalThrottlingStatus` independently report `available`, `warming_up`,
`unavailable`, or `unsupported`. CPU temperature remains unavailable because no
compatible CPU sensor source is integrated. The usage percentage is the busiest observed engine after
aggregating its process instances, not a vendor-reported total GPU load.
`vramUsedBytes` is the sum of dedicated-memory use across Windows-reported
adapters and is not attributed to the active game. `source` is
`windows_gpu_performance_counters`, `nvapi`, or both joined with `+`, depending
on the real readings returned. `temperatureSource` and
`thermalThrottlingSource` identify the corresponding sensor source separately.
Thermal throttling is reported only when NVAPI's thermal-protection reason bit
is present; other performance-decrease reasons are not classified as thermal.
When multiple NVIDIA adapters are present, temperature is the highest valid
core reading and the thermal state is true if any adapter reports thermal
protection; a missing reading on any enumerated adapter makes that aggregate
unavailable rather than silently partial. Missing counters, readings, and
unsupported hardware remain null and are not replaced with zero. Frametime is collected from RTSS Shared
Memory V2 when available, with an ETW `Present_Info` fallback for the active
manually started game session; source, permission, or sample limitations are
reported instead of fabricated values.

The Windows/NVIDIA integration test is opt-in and performs reads only:

```powershell
$env:KOPT_RUN_NVAPI_INTEGRATION_TESTS = '1'
dotnet test .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj --filter FullyQualifiedName~WindowsNvidiaGpuTelemetryApiIntegrationTests
```

`GET /api/v1/system/hardware` returns every non-Basic-Render-Driver adapter
reported by `Win32_VideoController` in `gpus`, with its own model, VRAM
capacity, status and `vramSource`. This includes integrated and discrete
adapters when Windows exposes both. Entries are not classified as integrated
or discrete and their order does not prove which adapter is primary or active.
The interface displays the first enumerated adapter by name only and prefixes
subsequent names with `Identificada:`. The legacy singular `gpu` property is
retained for compatibility and is the first enumerated adapter only. The
interface does not infer which adapter runs a game.

The preferred VRAM source is the 64-bit memory value belonging to the specific
Plug and Play display-device instance in the Windows display driver registry
(`windows_display_driver_registry`). A matching adapter entry is preferred over
WMI's `AdapterRAM`, which is a 32-bit field and cannot represent capacities
above 4 GiB reliably. WMI is a fallback only for a valid, representable value
(`windows_wmi_adapter_ram`). When multiple same-name driver entries report
conflicting capacities, VRAM is returned as `null` with
`vramStatus: "ambiguous"`; the API does not guess or substitute the WMI value.
`vramSource: "unavailable"` and a null capacity mean that no reliable value was
read.

```json
{
  "gpuStatus": "available",
  "gpu": {
    "model": "First Windows-enumerated adapter",
    "vramTotalBytes": 536870912,
    "vramStatus": "available",
    "vramSource": "windows_display_driver_registry"
  },
  "gpus": [
    {
      "model": "Integrated adapter",
      "vramTotalBytes": null,
      "vramStatus": "unavailable",
      "vramSource": "unavailable"
    },
    {
      "model": "Discrete adapter",
      "vramTotalBytes": 8589934592,
      "vramStatus": "available",
      "vramSource": "windows_display_driver_registry"
    }
  ]
}
```

### Solicitação persistente de temporizador de 1 ms

`GET /api/v1/system/timer-resolution` consulta e `PUT` altera
`{"enabled":true}` ou `{"enabled":false}`. A resposta é
`{"enabled":true,"applied":true,"error":null}`. Sem o serviço instalado, a API
retorna `503 TIMER_SERVICE_UNAVAILABLE`; falhas de aplicação retornam
`503 TIMER_RESOLUTION_UNAVAILABLE`.

`KOptTimerResolution` é um processo Windows separado, configurado para iniciar
com o Windows. Execute `install-timer-service.cmd` ou
`uninstall-timer-service.cmd` como Administrador, a partir da pasta do pacote.
O serviço usa a conta Windows `LocalService` (não `LocalSystem`) e seu estado
fica em `%ProgramData%\KOpt\TimerService\timer-resolution.json`; fechar a interface
ou o backend não desativa a solicitação. Desabilitar o switch a libera. Se o
serviço for parado, o Windows libera a solicitação quando o processo termina;
ao reiniciar, o serviço a retoma se o estado salvo continuar habilitado.

**Limite importante:** `timeBeginPeriod(1)` não é uma política global persistente.
No Windows 10 versão 2004 e posterior, a chamada não garante essa resolução
para outros processos; o Windows também pode limitar o efeito conforme o estado
do aplicativo. `applied` confirma apenas que o serviço mantém a solicitação,
não o temporizador efetivo do jogo nem ganho de desempenho. A chamada ocorre no
serviço, não no processo do jogo. O serviço não ativa a solicitação até que o
usuário habilite a opção; pode haver maior consumo de energia enquanto ativa.

### Avaliação de upgrades (Etapa 11)

`GET /api/v1/diagnostics/upgrades` combina o hardware identificado, a amostra
mais recente de telemetria e o estado da sessão detectada. A rota é somente
leitura; ela não altera configurações e não utiliza os cenários fictícios da
interface.

A resposta contém `status` (`insufficient_evidence` quando faltam medidas da
carga ou `rules_not_validated` quando as medidas básicas existem, mas ainda não
há regras de recomendação calibradas), `hardware`, `telemetry`, `activeGame`,
`evidence`, `missingEvidence`, `recommendations` e `evaluatedAt`. Neste build,
`recommendations` permanece vazio em ambos os estados: CPU global e processo
detectado, isoladamente, não comprovam gargalo nem justificam a compra de uma
peça.

Para evitar misturar estados diferentes, a amostra de telemetria só conta como
evidência se tiver até cinco segundos; a confirmação da sessão só conta se o
jogo tiver sido visto nos últimos dez segundos. Leituras antigas, futuras ou
com estado indisponível são listadas como dados necessários, nunca como
evidência atual.

Para desbloquear uma avaliação, ainda são necessários uso real da GPU e VRAM,
frametime médio/P95 coletado durante a mesma sessão, uso por núcleo ou processo,
capturas repetidas e comparáveis e, antes de indicar modelos específicos,
dados de placa-mãe/BIOS, fonte, memória, orçamento e mercado. A API identifica
explicitamente as lacunas; falhas e valores indisponíveis não são substituídos
por dados simulados. Não há alegações de FPS ou ganhos fixos.

Existe também a ferramenta offline `scripts/classificar_cpu.py`, que lê CSV ou
XLSX e gera um CSV de catálogo normalizado sem alterar o arquivo de origem.
Ela separa notas heurísticas de jogos e carga paralela, mas não as apresenta
como benchmarks; trabalho geral e renderização ficam “não classificados” até
haver critérios e resultados de referência adequados. Preço/mercado/fonte/data
são campos independentes e ficam vazios quando não existem na tabela. O
orçamento somente sinaliza se um preço fornecido cabe no limite; sem preço, o
resultado é inconclusivo. A plataforma pode ser informada pelo operador, mas a
compatibilidade com placa-mãe/BIOS, memória, refrigeração e fonte permanece
“não verificada”. Essa ferramenta não é chamada pela API, não escolhe uma peça
para compra e não altera as recomendações da rota. Requer Python 3.10 ou
posterior e não exige pacotes externos. Exemplos:

```powershell
python .\scripts\classificar_cpu.py "D:\Miguel\Area de trabalho\Ryzen AM4.xlsx" --plataforma AM4
python .\scripts\classificar_cpu.py "D:\Miguel\Area de trabalho\Familia_AMD_AM5.xlsx" --plataforma AM5
```

O padrão gera `<nome>_catalogo_exploratorio.csv` ao lado da planilha. Campos de
preço podem ser preenchidos no CSV gerado (`preco_brl`, `mercado_preco`,
`fonte_preco`, `data_preco`); sem preço, o estado do orçamento é inconclusivo.
Depois de preencher os preços, use `--orcamento 2500 --somente-dentro-orcamento`
para manter apenas opções com valor informado dentro do limite; se não houver
preço elegível, o script informa que não há resultados.
Compatibilidade é apenas anotada em campos para a pessoa preencher/revisar; o
script nunca a marca como verificada. O usuário deve revisar a saída e os dados
antes de usar qualquer opção como ponto de partida para pesquisa.

No frontend, `js/diagnostics.js` consulta essa rota ao iniciar a área após o
consentimento e pelo botão “Atualizar avaliação”. A resposta preenche o cartão
de evidências e os campos de hardware; erros HTTP, respostas fora do contrato e
backend desativado são exibidos como indisponibilidade, sem interromper os
demais painéis nem manter valores antigos como se fossem atuais. A interface
renderiza somente recomendações recebidas da API; com a resposta atual, a lista
permanece vazia e informa que não há sugestão validada.

Respostas de erro usam `{ "code": "VALIDATION_ERROR", "message": "...", "details": {} }`
e status HTTP apropriado (400/401/403/404/409/422/429/500). O cliente converte
erros HTTP, JSON inválido, falha de rede, cancelamento e timeout em
`KoptApiError`, preservando `status`, `code` e `details`.

Tweak IDs, dados de afinidade, prioridade e nomes de executáveis devem ser
validados novamente no backend. Operações de sistema exigem autorização explícita, allowlists, estado original
persistido e resultado verificável. A integração Ring 0 permanece desativada.

## Preferências, jogos e whitelist

As três rotas compartilham o mesmo documento persistido: `/games` e `/whitelist` são
visões de `games` e `whitelist` do arquivo de preferências, para não divergirem de
`PUT /preferences`. Com `apiEnabled: true` o backend é a fonte de verdade e o
`localStorage` passa a ser cache de leitura e fallback do modo simulação; a
interface só anuncia uma alteração como persistida depois que o servidor aceita e
devolve o estado normalizado.

O arquivo fica em `%LOCALAPPDATA%\KOpt\preferences.json` e pode ser trocado por
`KOpt:PreferencesFilePath` em `appsettings.json` ou por `KOpt__PreferencesFilePath`
na variável de ambiente; valor vazio significa o caminho padrão. A gravação é atômica
(arquivo temporário + substituição), e `updatedAt` só existe depois da primeira
gravação. Nomes de executáveis são revalidados no backend (minúsculos, sem
duplicatas) e aceitos apenas como nome de arquivo, nunca como caminho: `..`, `\`,
`/`, `:`, curingas, nomes acima de 255 caracteres e listas acima de 10.000 itens são
rejeitados. A interface permite importar executáveis separados por linha, vírgula
ou ponto e vírgula; a importação substitui a lista atual. `PUT /preferences` também
aceita a lista inteira no campo `games` e preserva preferências omitidas.
`affinityProfile` aceita `all`, `physical` e `smt`; `gamePriority`
aceita `normal`, `above` e `high`; `tweaks` aceita somente IDs conhecidos
(`windows-game-mode`, `high-performance-power-plan`, `hags`,
`telemetry-service-pause`, `advanced-registry-tuning` e os IDs do catálogo
experimental descritos abaixo). Arquivos preexistentes migram
`disable-background-services` para `telemetry-service-pause`; isso não executa
nem ativa nenhuma alteração do Windows. `advanced-registry-tuning` representa
um catálogo explícito de alvos informado pelo usuário e permanece
`pending_validation`; os alvos não são aplicados antes de revisão individual.

`gameExecutablePaths` é um mapa opcional de executável cadastrado para caminho
absoluto, por exemplo `{"game.exe":"C:\\Games\\Game\\game.exe"}`. O backend
normaliza o caminho, exige que o nome final corresponda ao executável cadastrado
e rejeita aspas, caracteres de controle e caminhos acima de 32.767 caracteres.
O arquivo precisa existir no computador para consultar ou aplicar ajustes por
aplicativo. O caminho é local à instalação/perfil e não é sincronizado.
`PUT /games/{executable}/path` recebe `{"path":"C:\\Games\\Game\\game.exe"}`
para associar; enviar `{"path":null}` ou uma string vazia remove a associação.
O resultado de GET/POST inclui `gameExecutablePaths` junto à lista de jogos.

### Ajustes por executável cadastrado

`GET /games/{executable}/tweaks` retorna `executable`, `pathConfigured`,
`fileExists` e dois estados de ajuste para o caminho associado. `fileExists`
confirma se o caminho atual aponta para um arquivo presente no computador do
backend; indisponibilidade do ajuste não é usada como substituto dessa indicação.
No host desktop, a seleção é feita pelo diálogo nativo do Windows, filtrado para
`.exe`; o caminho é guardado apenas nas preferências locais e nunca é enviado a
serviços externos. `POST
/games/{executable}/tweaks/{id}` usa o mesmo corpo de confirmação que
`POST /tweaks/{id}` e só aceita `high-performance-gpu` e
`disable-fullscreen-optimizations`. As duas operações exigem Windows, caminho
associado existente, confirmação informada e backup original persistido e
verificado antes da alteração. O estado final é relido; falha ao aplicar tenta
restaurar o snapshot, preservando-o se a restauração não puder ser confirmada.

Os ajustes alteram somente o valor com o caminho completo do aplicativo em
`HKCU\Software\Microsoft\DirectX\UserGpuPreferences` ou
`HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers`.
Preferências não relacionadas no mesmo valor são preservadas. Desativar restaura
o valor original (inclusive sua ausência), não um padrão presumido. Os snapshots
por aplicativo usam chaves `per-game|...` no diário `tweak-state.json`; após
encerramento inesperado, a recuperação deve confirmá-los antes de o backend
aceitar novas requisições. O perfil do usuário é o escopo da alteração; não há
elevação. As opções não prometem ganho de desempenho e podem alterar o
comportamento do aplicativo.

## Tweaks Windows (Etapa 9)

`GET /api/v1/tweaks` retorna o estado observado no Windows, quando disponível,
o estado gerenciado pelo K-OPT lido do diário, a disponibilidade, exigência
administrativa, reinicialização e motivo de indisponibilidade:

```json
{
  "tweaks": [
    {
      "id": "high-performance-power-plan",
      "enabled": false,
      "available": true,
      "requiresAdministrator": false,
      "rebootRequired": false,
      "limitation": null,
      "observedState": "enabled",
      "rollbackBackupAvailable": false
    }
  ]
}
```

O campo `enabled` reflete a configuração observada no Windows para
`windows-game-mode`, `hags`, `telemetry-service-pause`,
`game-bar-dvr-disable` e `disable-background-apps-hkcu`; para os demais ajustes,
reflete a presença de uma alteração gerenciada no diário.
`rollbackBackupAvailable` informa separadamente se há snapshot de reversão no
diário. `observedState` informa a leitura atual feita pelo backend: para
`windows-game-mode`, é `AllowAutoGameMode`; para
`high-performance-power-plan`, é o plano de energia ativo; para `hags`, é o
valor configurado em `HwSchMode` (não comprova que o driver aplicou HAGS);
para `game-bar-dvr-disable` e `disable-background-apps-hkcu`, são os valores
observados nas configurações do usuário atual. Os
estados possíveis incluem `enabled`, `disabled`, `inferred_disabled`,
`system_default`, `unavailable`, `unsupported`, `unknown` e
`pending_validation`.
Para `telemetry-service-pause`, `enabled` significa que o serviço DiagTrack está
parado e configurado como desativado para inicialização; `disabled` significa
que essa combinação não está aplicada. Essa leitura não implica que toda
telemetria do Windows esteja desativada. Para `advanced-registry-tuning`,
`pending_validation` informa que o catálogo de alterações foi especificado mas
cada opção ainda aguarda revisão individual de segurança, compatibilidade e
restauração; `limitation` explica que nada é aplicado automaticamente.
Os campos `available`, `requiresAdministrator`, `rebootRequired` e `limitation`
indicam se a operação do K-OPT pode ser solicitada. Quando algo já está ativo
no Windows, mas não existe backup gerenciado pelo K-OPT, a interface mostra o
estado observado e bloqueia o controle reversível quando não há estado original
conhecido para restaurar. O Modo de Jogo pode ser desligado mesmo se tiver sido
ativado fora do K-OPT: o backend captura e verifica o valor atual antes da
alteração e restaura esse valor ao reativá-lo. HAGS também pode ser ativado ou
desativado quando já estava configurado externamente, após capturar e verificar
o estado original no diário do K-OPT. Para o DiagTrack pausado externamente,
sem backup próprio do K-OPT, a interface informa o estado e bloqueia a
restauração, pois o modo de inicialização anterior não pode ser deduzido.

Na interface Performance/Tweaks, `observedState` aparece como rótulo principal;
a linha explicativa separa backups gerenciados e limitações. Quando
`HwSchMode` está ausente, `observedState` é `inferred_disabled`: a interface
mostra o controle em estado neutro (sem seleção), com a informação de que o
Windows/driver decide o comportamento padrão; isso não confirma se HAGS está
efetivamente ativo ou desativado. O botão “Atualizar estados do Windows”
consulta novamente todos os estados exibidos nesta área, incluindo Modo de Jogo
e HAGS.
Estados indisponíveis ou desconhecidos continuam bloqueando o controle. Falhas
de leitura são registradas por ID do ajuste, tipo de exceção e HRESULT, sem
registrar valores do Registro.

Validação da exibição do estado (2026-10-14): antes, o estado observado ficava
apenas em uma linha secundária de 9 px, enquanto o rótulo principal descrevia
somente se o K-OPT mantinha uma alteração. O rótulo principal agora mostra o
estado do Windows; padrões, falhas, estados desconhecidos e respostas ausentes
da API têm textos próprios, e o resumo separa estados ativos, desativados e sem
confirmação. Falhas de leitura também geram log sanitizado com ID, tipo de
exceção e HRESULT. Os testes passaram com 151 testes da API e 31 do host
aprovados, um teste Windows opt-in ignorado; `node --check` e a publicação MSI
1.0.3 passaram. O log do perfil de teste registrou que a política de grupo
bloqueou a inicialização do helper elevado do HAGS (erro Win32 1260); isso
impede essa operação de alteração, mas não determina o estado observado do
Registro. O MSI 1.0.3 foi copiado para a pasta de entrega e conferido por
versão, arquivos e SHA-256. Ainda é necessário conferir a interface após
instalar essa versão no perfil de teste.

O teste de renderização local com respostas controladas confirmou rótulos
distintos para ativado, desativado, padrão, indisponível e não aplicável, com
texto principal e explicativo em 11 px; uma falha da API bloqueou os controles
e mostrou “Estado indisponível”. Na mesma abertura direta por `file://`, foi
observado um erro separado e preexistente: `script.js` chama
`loadUpgradeAssessment()`, mas essa função não existe no `js/diagnostics.js`
atual. A falha ocorre depois da inicialização inicial dos painéis e não foi
alterada neste trabalho; deve ser corrigida em uma tarefa própria.

`POST /api/v1/tweaks/{id}` recebe `enabled`,
`informedConfirmation` e `rollbackBackupAcknowledged`; ambos os campos de
confirmação devem ser `true`. O campo opcional `value` é aceito somente pelo
ajuste `win32-priority-separation`. Para ativá-lo, o cliente também deve enviar
`value` como `38` (`0x26`) ou `42` (`0x2A`); qualquer outro valor é rejeitado.
Além disso, para ativar um ajuste, o backend captura o
estado original, grava atomicamente em disco e relê/verifica o backup **antes**
da mutação. A resposta informa sucesso, estado e necessidade de reinicialização.
Uma operação indisponível retorna HTTP 503 e uma mensagem explicativa. O front
end exige confirmação por operação e não salva toggles de demonstração como se
fossem alterações reais.

Quando há várias alterações pendentes, a interface mantém uma única confirmação
informada, mas envia uma requisição separada para cada ajuste, sequencialmente.
Uma falha é reportada e não impede a tentativa dos ajustes seguintes; o resumo
final distingue operações confirmadas e falhas parciais. Desativar um ajuste
gerenciado solicita ao backend a restauração do backup original, não a gravação
de um valor padrão presumido.

O endpoint legado `POST /api/v1/tweaks/apply` retorna `410 Gone` sem executar
alterações. Use exclusivamente `POST /api/v1/tweaks/{id}`, que passa pelo
gerenciador com backup persistido e restauração verificável.

TweakIDs atualmente implementados:

* `high-performance-power-plan`: captura o GUID do plano ativo via
  `PowerGetActiveScheme`, ativa o plano padrão do Windows “Alto desempenho”
  (`8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c`) via `PowerSetActiveScheme` e restaura
  o GUID anterior ao desativar. Se o plano já estiver ativo, não tenta ativá-lo
  de novo nem registra um backup; reporta que nenhuma alteração foi necessária.
  Não requer administrador nem reinicialização.
* `windows-game-mode`: altera somente
  `HKCU\Software\Microsoft\GameBar\AllowAutoGameMode`. O backup contém
  existência original, tipo e conteúdo; desativar restaura inclusive ausência
  prévia do valor. O status lê o valor observado no Windows, inclusive quando
  foi alterado fora do K-OPT. Desativar restaura o snapshot original permanente;
  se o valor já estiver na linha de base, nenhuma alteração é feita.
* `game-bar-dvr-disable`: consulta e altera somente os DWORDs
  `HKCU\System\GameConfigStore\GameDVR_Enabled` e
  `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\AppCaptureEnabled`.
  O tweak ativado grava 0 nos dois valores; desativá-lo restaura exatamente os
  valores previamente capturados, inclusive valores ausentes. O status é
  `enabled` somente quando ambos estão em 0, `disabled` quando ambos estão em
  1, `system_default` quando algum valor está ausente e `unknown` para valores
  inconsistentes ou de tipo não suportado. A alteração é do perfil do usuário
  atual, não requer elevação e pode afetar gravações/capturas de jogos.
* `disable-background-apps-hkcu`: consulta e altera somente o DWORD
  `HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications\GlobalUserDisabled`.
  O tweak ativado grava 1 para restringir a execução em segundo plano; ao
  desativá-lo, restaura existência, tipo e conteúdo originais. Valor ausente é
  apresentado como `disabled` (padrão observado); tipos ou valores não
  reconhecidos resultam em `unknown`. A alteração é global ao perfil atual e
  pode afetar notificações e atualizações em segundo plano.
* `telemetry-service-pause`: lê o serviço fixo `DiagTrack` por WMI e consulta
  seu modo de inicialização e se está em execução. A confirmação explica que a
  ação altera apenas esse serviço e que o K-OPT não cria nem verifica pontos de
  restauração. Para pausar, o backend captura e persiste o modo original e o
  estado de execução; o helper fixo do host solicita UAC e usa APIs do Service
  Control Manager para configurar a inicialização como desativada e parar o
  serviço. Essa configuração persiste após fechar o K-OPT e reiniciar o Windows
  até o usuário solicitar a restauração. Para restaurar, repõe o tipo de
  inicialização e a condição de execução capturados. O controle permanece
  restrito ao serviço DiagTrack e não desativa toda a telemetria do Windows. É
  necessário o executável do host desktop ao lado do backend e a operação exige
  elevação. Cancelar UAC, falta de permissão ou bloqueio do
  Windows não aciona uma rota alternativa; os erros são informados e backups
  não confirmados são mantidos. O suporte não é inferido pela edição Home/Pro:
  a operação tenta o fluxo normal e respeita qualquer negação efetiva do
  Windows, sem contornar políticas, ACLs ou controles de segurança.
* `hags`: lê `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode`
  na visão de 64 bits. Aplicar/desativar inicia `KOpt.Desktop.exe` com `runas`,
  exibindo o consentimento UAC para cada operação. O helper tem comandos fixos
  `enable`, `disable` e `restore`, aceita apenas o backup fixo do HAGS e não
  recebe caminhos arbitrários. Ativar grava DWORD 2; desativar grava DWORD 1;
  quando o backup original já representa o estado desativado (inclusive valor
  ausente), a operação restaura exatamente esse snapshot. O backup é gravado e
  verificado antes da elevação; também permite desativar uma configuração
  previamente alterada fora do K-OPT. Cancelar o UAC não aplica alteração nem
  solicita uma segunda elevação. Se a Política de Grupo bloquear a inicialização
  do helper (Win32 1260), a operação falha sem tentar uma segunda elevação e
  sem contornar a política. A mudança pode exigir reinicialização; o valor do
  Registro não comprova eficácia do driver.

Se a ativação de um ajuste falhar após a gravação do backup, o backend tenta
restaurar imediatamente o estado original e confirma a restauração. Em caso de
falha nessa compensação, preserva o backup no diário e retorna um erro
`TWEAK_OPERATION_FAILED` com indicação de que a reversão não foi confirmada.
Ao consultar o status ou iniciar outra aplicação, backups cujo estado original
já está presente são reconciliados/removidos; isso corrige diários antigos de
tentativas que falharam sem alterar o estado do Windows.

Os ajustes experimentais que alteram valores do perfil mantêm seus snapshots no
diário persistente. Se o K-OPT terminar normalmente, essas alterações permanecem
aplicadas como configurações do usuário até serem desativadas pelo K-OPT. O
backend grava um marcador em `%LOCALAPPDATA%\KOpt\experimental-run-state.json`;
se detectar encerramento anterior sem parada limpa, restaura esses snapshots
antes de começar a aceitar requisições. Falha de recuperação impede a
inicialização do backend e mantém o backup para nova tentativa. Uma interrupção
de energia ou falha do Windows pode adiar a recuperação até a próxima
inicialização do K-OPT. A solicitação de temporizador é mantida separadamente
pelo serviço Windows `KOptTimerResolution`; fechar a janela ou encerrar o
backend não a desativa. Ela continua até o usuário desativar o controle no
aplicativo ou remover/parar o serviço. Se o próprio serviço terminar, o Windows
encerra a solicitação feita pelo processo; isso não garante uma resolução global
de 1 ms nem efeito em outro processo.

O helper do DiagTrack só aceita as operações fixas `pause` e `restore`, o
serviço `DiagTrack` e snapshots com tipos de inicialização restauráveis. Não
aceita serviço, comando ou caminho arbitrário. Se o serviço já estiver pausado
fora do K-OPT sem backup conhecido, ele não inventa o estado anterior nem
oferece restauração. `advanced-registry-tuning` continua indisponível como ajuste agregador:
nenhuma operação em lote é permitida. Os alvos listados são avaliados e
executados somente por seus IDs individuais, quando descritos como disponíveis
na tabela abaixo. Isso não representa detecção de Política de Grupo. O valor
`VisualFXSetting` foi extraído como `visual-effects-performance`, um controle
individual de HKCU.

O catálogo recebido inclui `Win32PrioritySeparation`;
`NetworkThrottlingIndex`, `SystemResponsiveness` e a tarefa MMCSS `Games`;
`TcpAckFrequency`/`TCPNoDelay` por interface de rede;
`DisablePagingExecutive`; `PowerThrottlingOff`; tempos de encerramento e
`AutoEndTasks`; opções NTFS de último acesso e nomes 8.3;
`GameDVR_FSEBehaviorMode`/`GameDVR_DXGIHonorFSEWindowsCompatible`;
`VisualFXSetting`; configurações de aceleração do mouse;
`MouseDataQueueSize`; visibilidade de core parking; e
`Delivery Optimization DownloadMode`. A presença no catálogo não implica
aprovação, recomendação ou suporte operacional.

O estado ativo e os backups ficam em `%LOCALAPPDATA%\KOpt\tweak-state.json`,
um diário JSON separado para preservar sem alteração o formato-array já usado
por `%LOCALAPPDATA%\KOpt\process-state.json`. Em falha de restauração o backup
permanece no diário; arquivo ilegível também bloqueia novas operações.

### Arquivo permanente das configurações originais

Após o aceite do EULA, a primeira consulta a `GET /api/v1/tweaks` captura os
estados reais dos ajustes globais disponíveis e persiste cada snapshot antes de
liberar seus controles. Para ajustes por executável, a captura acontece quando
o caminho completo cadastrado existe e o ajuste é suportado. A API só informa o
snapshot como disponível depois de reler e verificar sua gravação. Se a captura
ou a verificação falhar, a consulta falha explicitamente e a interface mantém
os controles bloqueados. O backend também garante um snapshot antes de qualquer
mutação, mesmo se a primeira consulta de status não tiver ocorrido.

Os snapshots são gravados em
`%LOCALAPPDATA%\KOpt\OriginalSettings\original-settings.json`. Esse arquivo é
separado do diário transacional `tweak-state.json`: contém somente o identificador
do alvo, o snapshot original necessário à recuperação e a data de captura, não
os valores de desempenho pedidos pelo catálogo, preferências ou logs. Snapshots
de Registro preservam existência, tipo e conteúdo; serviços, plano de energia e
ajustes por executável preservam os dados específicos necessários para
reconstruir o estado observado.

O arquivo é atualizado atomicamente e a gravação é relida/verificada antes da
mutação. Se a persistência não puder ser confirmada, a alteração do Windows não
é iniciada. O primeiro snapshot de cada alvo é imutável: desativar/reverter um tweak,
restaurar o diário transacional ou ativá-lo novamente não substitui nem apaga
essa cópia permanente. Desativar os ajustes gerenciados restaura e verifica a
linha de base permanente, que pode ser diferente de “desativado” caso a opção
já estivesse ativa na primeira captura. A resposta da operação informa o estado
observado depois da restauração, não o valor do pedido `enabled: false`. Uma
restauração também substitui mudanças manuais feitas depois da captura. Para
ajustes por executável, cada caminho/alvo recebe uma entrada distinta; dados de
compatibilidade não gerenciados pelo K-OPT são preservados no snapshot.

O diretório fica no perfil Windows do usuário, fora da pasta de instalação.
A desinstalação normal do aplicativo não o remove; apagar o perfil, limpar
manualmente `%LOCALAPPDATA%\KOpt` ou usar uma ferramenta de limpeza ainda pode
removê-lo. O K-OPT não restaura automaticamente os snapshots ao ser desinstalado
e não oferece aqui uma operação em lote para aplicá-los.

Essa captura só pode registrar um estado original quando o K-OPT ainda o observa
na primeira consulta após o aceite ou antes da primeira mutação. Em instalações
existentes, a captura inicial registra o estado observado nesse momento; não
consegue reconstruir valores anteriores nem desfazer alterações feitas antes
desta versão. O usuário deve considerar que esse estado pode já conter tweaks
alterados anteriormente. Se houver uma entrada antiga no diário transacional,
o backend a arquiva antes de reconciliar ou restaurar esse estado. O arquivo
`tweak-state.json` estar vazio significa que não há snapshot transacional antigo
para essa migração.

`system-timer-resolution` é uma solicitação temporária feita pelo serviço do
K-OPT, não uma configuração permanente do Windows a ser guardada nesse arquivo.
O serviço libera sua própria solicitação quando desativada ou encerrada; isso
não representa nem restaura uma resolução global original.

`win32-priority-separation` consulta
`HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl\Win32PrioritySeparation`
na visão de Registro de 64 bits e retorna `configuredValue` em `GET /tweaks`.
O controle altera somente esse valor global para todos os aplicativos, exige
UAC a cada alteração e requer reinicialização para que o Windows releia a
configuração. A UI permite escolher somente `0x26` ou `0x2A`; quando o valor
atual não é nenhum deles, a seleção inicial é `0x26`. Se o valor original não
existir, a restauração remove o valor em vez de impor um padrão. Tipos de
Registro diferentes de `REG_DWORD` são bloqueados. O helper do host aceita
somente a operação fixa, os dois valores permitidos e snapshots DWORD
validados; não aceita caminhos, nomes de valor ou comandos da página. Os testes
usam adapters falsos e verificam o contrato do helper sem escrever no Registro
real. Não há evidência de ganho de FPS/frametime nem de menor jitter atribuível
a esses valores.

Os IDs `network-throttling-index`, `system-responsiveness`,
`mmcss-games-gpu-priority`, `mmcss-games-priority`,
`disable-paging-executive`, `power-throttling-off`,
`ntfs-disable-last-access-update`, `ntfs-disable-8dot3-name-creation`,
`mouse-data-queue-size`, `core-parking-visibility` e
`delivery-optimization-download-mode` são operações individuais de `REG_DWORD`
em alvos fixos de HKLM na visão de 64 bits. `GET /tweaks` lê o estado/valor
atual; `POST /tweaks/{id}` exige confirmação e backup verificado e usa somente
o helper elevado do host. Cada entrada mantém seu próprio snapshot, e a
restauração repõe o valor DWORD original ou remove o valor se ele não existia.
As operações disponíveis exigem Administrador e reinicialização; não há
detecção de Política de Grupo nem alegação de eficácia ou ganho de desempenho.
`system-responsiveness` aceita somente `0`, `10` ou `20` (padrão documentado
`20`); a documentação MMCSS do Windows diz que valores abaixo de `10` são
tratados como `20`, portanto `0` não é descrito como reserva zero.
`mmcss-games-gpu-priority` define o campo `GPU Priority` como `8`, mas a
documentação do Windows informa que MMCSS ainda não usa esse campo. Os outros
valores são fixos por ID e não podem ser fornecidos livremente pelo cliente.
Esses valores foram implementados conforme a lista aprovada, mas não são
recomendações: podem afetar globalmente outros aplicativos, áudio, vídeo,
energia, memória, sistema de arquivos, entrada ou atualização do Windows.

O helper aceita somente IDs, valores e snapshots DWORD previstos em allowlists
fixas; não recebe caminho de Registro, nome de valor, comando ou script da
página. Os testes usam adapters falsos e validam o contrato do helper, sem
exibir UAC nem escrever no Registro real.

Os testes unitários usam adapters falsos, não alteram o Windows, e cobrem
backup, aplicação, estado e restauração. A execução real do DiagTrack/HAGS exige
Windows, o host e o consentimento UAC; testes automatizados não exibem UAC, não
controlam o serviço e não escrevem no Registro da máquina.

### Catálogo experimental

“Experimental” não significa ganho de desempenho comprovado. Os ajustes
operacionais descritos acima têm controles individuais e confirmação. Os itens
bloqueados permanecem apenas informativos até que tenham mecanismo concreto,
estado observável e reversão verificável.

| IDs da proposta | Decisão nesta versão |
| --- | --- |
| `system-timer-resolution` | Solicitação opcional mantida pelo serviço Windows `KOptTimerResolution`, independente da sessão de jogo e da janela do aplicativo. O serviço persiste o estado em `%ProgramData%\KOpt\TimerService\timer-resolution.json`, mantém a solicitação enquanto habilitada e a libera ao desabilitar ou quando o serviço termina. Instalação e remoção exigem execução administrativa dos scripts distribuídos. O estado indica apenas que o serviço fez a solicitação: desde Windows 10 2004, `timeBeginPeriod` não garante resolução global nem que um jogo em outro processo receba 1 ms. Sem ganho comprovado; pode aumentar o consumo de energia. |
| `high-performance-gpu`, `disable-fullscreen-optimizations` | Disponíveis somente por executável cadastrado, com caminho absoluto associado, confirmação, snapshot individual persistido e restauração verificada. Não há alteração global nem promessa de ganho. |
| `visual-effects-performance` | Disponível como ajuste experimental apenas no perfil do usuário atual: define `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects\VisualFXSetting` como DWORD `2`, consulta o valor e restaura existência, tipo e conteúdo anteriores pelo diário. Pode reduzir efeitos visuais da área de trabalho; não há ganho comprovado em jogos. |
| `game-bar-dvr-disable`, `disable-background-apps-hkcu` | Implementados como controles experimentais individuais, limitados ao perfil atual, com valores observados, backup persistente, verificação e recuperação após encerramento inesperado. Sem ganho comprovado; podem afetar captura de jogos e execução de apps em segundo plano. |
| `process-priority-high`, `cpu-affinity-pcores` | Não são tweaks independentes: prioridade e afinidade usam o fluxo de sessão do Modo Jogo. O perfil atual não afirma detectar P-cores/CCD de maneira portável. |
| `working-set-trim-background` | Bloqueado: remover páginas do conjunto de trabalho não permite restaurar exatamente a residência anterior na memória. |
| `disable-memory-compression`, `network-throttling-disable`, `system-responsiveness-gaming`, `tcp-nodelay`, `background-process-suspend` | Bloqueados até haver alvos estritos, leitura de estado, mecanismo suportado e reversão verificável. `background-process-suspend` também exige seleção explícita e proteção de processos críticos e whitelist. |
| `mmcss-priority-boost` | Bloqueado: alterar regras/prioridades do MMCSS pode afetar outros aplicativos e não há ajuste por jogo com restauração verificada. |
| `directstorage-bypass-io` | Bloqueado: não há chave genérica suportada para ignorar o fluxo DirectStorage de um jogo. |
| `hibernate-file-disable` | Bloqueado: altera configuração global de energia e não há fluxo de reversão validado para este ajuste. |
| `paged-pool-quota-boost` | Bloqueado: limites de pool paginado são gerenciados pelo Windows; não há ajuste genérico suportado e reversível para jogos. |
| `hags`, `telemetry-service-pause` | HAGS exige host/elevacão e continua sujeito à compatibilidade do Windows/driver; DiagTrack tem operação fixa com UAC descrita acima. Ambos são limitados e não justificam promessas gerais de desempenho. |
| `Win32PrioritySeparation` | Disponível como ajuste individual: permite `0x26`/`0x2A`, consulta o valor atual e exige UAC, backup/restauração exatos e reinicialização. É global; não há ganho validado de FPS/frametime ou jitter. |
| `NetworkThrottlingIndex`, `SystemResponsiveness`, tarefa MMCSS `Games` | Disponíveis por IDs individuais, com alvo fixo, UAC, backup e restauração verificados. São configurações globais e podem afetar áudio, vídeo e outros aplicativos. Os valores não demonstram quantum 3:1 ou ganho em jogos; `SystemResponsiveness` abaixo de 10 é tratado como 20, e MMCSS não usa `GPU Priority`. |
| `tcp-ack-frequency`, `tcp-nodelay` | Bloqueados individualmente: exigiriam selecionar uma interface e afetariam todo o tráfego TCP nela. A espera do algoritmo Nagle não é fixa em 200 ms e as chaves não garantem menor latência em jogos. A API informa `available: false` com a limitação; não há alteração. |
| `DisablePagingExecutive`, `PowerThrottlingOff` | Disponíveis como controles globais individuais com UAC, backup e restauração verificados. Podem aumentar memória residente ou consumo; não há medição demonstrada de ganho. |
| `shutdown-wait-to-kill-service-timeout`, `shutdown-wait-to-kill-app-timeout`, `shutdown-hung-app-timeout`, `shutdown-auto-end-tasks` | Bloqueados individualmente: reduzir tempos ou encerrar apps pode interromper gravações e serviços ou causar perda de trabalho não salvo; isso não otimiza a sessão de jogo. A API informa `available: false` com a limitação; não há alteração. |
| `NTFSDisableLastAccessUpdate`, `NtfsDisable8dot3NameCreation` | Disponíveis como controles globais individuais com UAC, backup e restauração verificados. A criação de nomes 8.3 pode ser necessária para compatibilidade; desativar a atualização de último acesso não comprova redução útil de I/O em jogos. |
| `game-dvr-fse-behavior-mode`, `game-dvr-dxgi-honor-fullscreen-compatible` | Bloqueados como política global porque podem alterar a apresentação de todos os jogos. `disable-fullscreen-optimizations` opera somente no executável associado, com backup e restauração verificados. |
| `mouse-acceleration` | Bloqueado: altera a preferência de movimento do ponteiro do perfil inteiro e pode contrariar a preferência pessoal; jogos que usam Raw Input podem ignorá-la. A API informa `available: false` com a limitação; não há alteração. |
| `MouseDataQueueSize` | Disponível como controle global individual com UAC, backup e restauração verificados. Exige reinicialização e não há evidência de perda de entrada que justifique o valor proposto. |
| `Attributes` de core parking | Disponível como controle individual com UAC, backup e restauração verificados. O valor apenas expõe uma opção avançada de energia; não desestaciona núcleos. |
| Delivery Optimization `DownloadMode` | Disponível como controle global individual com UAC, backup e restauração verificados. Não prova que o compartilhamento P2P esteja causando latência em jogos; não se promete redução de ping. |

A lista aparece na interface com controles individuais somente para ajustes
implementados. Os dois ajustes por aplicativo exigem associação de caminho;
os IDs bloqueados são reconhecidos pela API, retornam indisponibilidade com
motivo e não fazem alterações. O identificador agregador
`advanced-registry-tuning` permanece em `pending_validation` e nunca aplica os
IDs individuais em conjunto.
Nenhum ganho de FPS, redução de ping ou melhoria de frametime é alegado.

A interface consulta disponibilidade/estado com `getTweaks()` e envia cada
alteração pela abstração `applyTweak()` do cliente central em `js/api-client.js`;
`js/tweaks.js` controla confirmação, atualiza o estado após a resposta e bloqueia
opções indisponíveis. Não duplique chamadas `fetch` em `script.js`, nem exponha
tokens Bearer no código do navegador. O resumo visual separa alterações leves,
HAGS (reinicialização) e ajustes avançados, sem classificar opções bloqueadas
como ajustes de baixo risco.

```json
// GET /api/v1/preferences — 200
{
  "whitelist": ["discord.exe", "spotify.exe"],
  "games": ["valorant.exe"],
  "monitorEnabled": false,
  "affinityProfile": "all",
  "gamePriority": "normal",
  "tweaks": { "hags": false, "windows-game-mode": false },
  "storageStatus": "ok",
  "updatedAt": "2026-09-29T12:00:00+00:00"
}
```

`storageStatus` descreve a leitura do armazenamento: `ok` (arquivo legível ou
ausente, com os padrões aplicáveis) e `recovered` (arquivo inválido colocado em
quarentena como `preferences.corrupt-<timestamp>.json`, com os padrões devolvidos).
Um arquivo legível com entradas fora do contrato é aceito parcialmente: as entradas
inválidas são descartadas com log de aviso e o restante é mantido. Falha real de
leitura responde 503 `PREFERENCES_UNAVAILABLE` sem tocar no arquivo; falha de
escrita responde 500 `PREFERENCES_WRITE_FAILED`.

```json
// POST /api/v1/games — 201
{ "games": ["valorant.exe", "cs2.exe"], "storageStatus": "ok", "updatedAt": "2026-09-29T12:01:00+00:00" }

// POST /api/v1/games — 409 (duplicado)
{ "code": "ALREADY_EXISTS", "message": "cs2.exe já está cadastrado na lista de jogos.", "details": { "field": "games", "executable": "cs2.exe" } }

// POST /api/v1/games — 400 (nome inválido)
{ "code": "VALIDATION_ERROR", "message": "Nome de executável inválido em a lista de jogos: '..\\evil.exe'.", "details": { "field": "games", "invalidValue": "..\\evil.exe", "reason": "path_traversal" } }

// DELETE /api/v1/games/{executable} — 404
{ "code": "NOT_FOUND", "message": "unknown.exe não está cadastrado na lista de jogos.", "details": { "field": "games", "executable": "unknown.exe" } }
```

A whitelist usa as mesmas regras em `/api/v1/whitelist` (GET/POST/DELETE), com a
lista em `entries`. Requisições com JSON inválido respondem 400 `VALIDATION_ERROR`
no formato padronizado acima, em vez de um payload de `ProblemDetails`.

## Sessões e ações do Modo Jogo

`GET /api/v1/game-mode/session` informa o estado da sessão manual ativa. A
detecção observa executáveis cadastrados, mas nunca inicia sessão nem aplica
ações automaticamente. O cadastro começa vazio e compara nomes de processos
com `preferences.games`; não classifica aplicativos por catálogo/loja nem
verifica se o executável é um jogo.
`processReadDurationMs` e `skippedProcessCount` descrevem a leitura real de
processos com `Process.GetProcesses()` (BCL do .NET, Ring 3).

`POST /api/v1/game-mode/session` inicia explicitamente uma sessão para um
processo já em execução. Requer monitoramento habilitado e executável cadastrado. O pedido
aceita `executable`, `affinityProfile` (`all`, `physical`, `smt`) e
`gamePriority` (`normal`, `above`, `high`); perfis e prioridade são revalidados
no servidor. Sem `executable`, escolhe o primeiro jogo cadastrado. O sistema
escolhe determinísticamente o processo correspondente de menor PID.

`POST /api/v1/game-mode/session/end` encerra a sessão registrada e tenta
restaurar os estados originais. Afinidade/prioridade só são aplicadas pelo
pedido explícito de início de sessão. **Nenhum processo
secundário é rebaixado, suspenso ou encerrado**, independentemente da whitelist.
`processActionsApplied` e `detailedActions` informam apenas as ações confirmadas
ou erros explícitos para o PID do jogo.

Antes de cada alteração, o backend grava atomicamente prioridade, afinidade,
PID, executável e horário de início do processo no diário
`%LOCALAPPDATA%\KOpt\process-state.json`. Na inicialização e no encerramento da
sessão, tenta restaurar os valores e verifica o resultado. Se o diário não puder
ser lido/escrito, se a identidade do PID não puder ser confirmada, ou se uma
restauração anterior continuar pendente, ele falha em modo fechado e não inicia
outra alteração. A identidade inclui PID, executável e horário de início para
evitar aplicar estado antigo a um PID reutilizado.

Restauração é uma tentativa persistida e verificada, **não uma garantia absoluta**:
perda de energia, encerramento forçado, falha de armazenamento, encerramento do
processo ou permissões do Windows podem impedir a confirmação. Falhas e estados
pendentes são registrados no diário e expostos em `lastSession.restorations`;
após reiniciar, o backend tenta a recuperação novamente. Um PID reutilizado nunca
é alterado.

Há um teste de integração Windows opt-in que inicia um `powershell.exe` auxiliar,
aplica afinidade física e prioridade acima do normal, simula recuperação após
reinicialização do gerenciador e verifica os valores originais. Ele usa um diário
temporário e encerra somente o processo que iniciou. Para executá-lo:

```powershell
$env:KOPT_RUN_PROCESS_ACTION_INTEGRATION_TESTS = '1'
dotnet test .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj --filter FullyQualifiedName~WindowsProcessActionIntegrationTests
```

Afinidade `all` preserva a máscara atual do processo. `physical` e `smt` usam a
topologia de processadores fornecida pelo Windows; se a consulta não for
suportada, envolver múltiplos grupos ou não produzir uma máscara segura, a ação
falha sem aplicar afinidade. As ações de afinidade/prioridade só são executadas
no Windows. `startTimeReliable` e `durationSeconds` são conservadores: sessões
iniciadas manualmente, jogos já em execução na primeira observação e sessões com
perda de visibilidade não recebem duração calculada como exata.

```json
{
  "status": "active",
  "monitoringEnabled": true,
  "processStateKnown": true,
  "pollIntervalMs": 2000,
  "processReadDurationMs": 4.8,
  "skippedProcessCount": 0,
  "game": {
    "executable": "valorant.exe",
    "pid": 18420,
    "firstObservedAt": "2026-09-29T12:03:41.2+00:00",
    "lastSeenAt": "2026-09-29T12:03:47.2+00:00",
    "startTimeReliable": true
  },
  "lastSession": null,
  "additionalMatches": ["cs2.exe"],
  "processActionsApplied": [],
  "detailedActions": [],
  "lastError": null,
  "observedAt": "2026-09-29T12:03:47.2+00:00"
}
```

- `status`: `idle` (nenhuma sessão iniciada manualmente), `active` (sessão iniciada) ou
  `unavailable` (a lista de processos não pôde ser lida). `processStateKnown` é
  `false` quando a última leitura falhou, mesmo que uma sessão siga aberta.
- `monitoringEnabled` reflete a preferência `monitorEnabled`. Com ela desativada, o
  backend **não** lê a lista de processos e `processReadDurationMs` fica `null`.
- `startTimeReliable` é `false` quando a hora de início do jogo não foi observada
  com segurança, inclusive em sessões iniciadas manualmente. `durationSeconds`
  aparece apenas em `lastSession` e fica `null` se o início não for confiável ou
  houver perda de visibilidade.
- `lastSession.endReason`: `process_exited`, `game_unregistered`,
  `monitoring_disabled`, `monitor_stopped` ou `manual_end`.
  `visibilityLossDuringSession` indica falha de leitura; nesse caso a duração fica
  indisponível.
- `additionalMatches` lista outros jogos cadastrados também em execução; o jogo
  principal é o de menor PID, de forma determinística.
- `processReadDurationMs` e `skippedProcessCount` mostram o custo real da última
  leitura e quantos processos negaram leitura (requisito de baixo consumo).
- Intervalos: 2 s com consumidor ativo e 10 s em ociosidade; a leitura só acontece
  com o monitoramento ativo e a lista de jogos não vazia. O casamento compara o nome
  do processo acrescido de `.exe` com a lista de jogos, sem diferenciar
  maiúsculas/minúsculas.
- Limitações: o monitor usa APIs de modo usuário (Ring 3), sem driver/RDPMC/RDMSR.
  Alguns anti-cheats podem bloquear leitura ou alteração de processos; não há
  garantia de compatibilidade. As ações não elevam privilégios e podem ser
  recusadas pelo Windows. A whitelist permanece armazenada, mas não é usada nas
  ações atuais porque nenhum processo secundário é alterado.

## Escopo atual

O frontend é HTML/CSS/JavaScript e a API local é ASP.NET Core. Sem a API, os
painéis de processos e medições mostram indisponibilidade; não existe fallback
com valores de hardware/sessão inventados. Com a API habilitada, a CPU global
usa `GetSystemTimes`; `/system/processes` enumera o snapshot real do Windows em
Ring 3 e retorna PID, working set, prioridade e CPU amostrada. A primeira
amostra de CPU pode ser nula e processos inacessíveis/encerrados são contados
como ignorados. O usuário pode cadastrar executáveis do inventário na whitelist
ou na lista de jogos, sem alterar esses processos. As listas de jogos e
whitelist começam vazias.

O monitor apenas observa processos cadastrados; a sessão e ações de afinidade/
prioridade só começam após solicitação explícita do usuário. Frametime é lido
preferencialmente de `RTSSSharedMemoryV2` (RTSS V2.5+); quando não há amostra
recente para o PID, a API tenta ETW pelo evento `Present_Info` do provedor
`Microsoft-Windows-DxgKrnl`. A resposta identifica `source` como
`rtss_shared_memory_v2`, `windows_etw_presentmon` ou `none`; ausência de amostras
é indicada por `available: false` e `status` (`no_active_session`,
`warming_up` ou `unavailable`). O resumo de frame pacing usa somente as amostras
reais, requer pelo menos 30 para contar variações e não atribui causa nem
diagnóstico de gargalo. GPU/VRAM utilizadas, temperaturas e L3 por processo
continuam indisponíveis sem fontes reais compatíveis.

HAGS é lido do `HwSchMode` na visão de Registro de 64 bits (`enabled` para DWORD
2, `disabled` para DWORD 1). Se o valor estiver ausente, o estado é
`inferred_disabled`: não há valor explícito e o Windows/driver decide o
comportamento padrão; o estado neutro na interface não afirma que o recurso
esteja ativo ou desativado. O usuário pode solicitar
ativação/desativação com confirmação, backup verificado, UAC e aviso de
reinicialização; isso não depende de um Ponto de Restauração do Windows. O valor
no Registro não confirma que o driver efetivamente ativou HAGS. Ring 0/PMU não
está implementado. O host desktop pode abrir
Proteção do Sistema por ação IPC fixa e allowlisted; o aplicativo não cria nem
verifica pontos de restauração.

Whitelist, executáveis monitorados, preferências do monitor e seleções de tweaks
ficam no arquivo do backend quando a integração está habilitada; sem a API, ou
quando ela está indisponível, o `localStorage` do navegador é usado como cache e
fallback, e a interface informa qual fonte foi usada. Esses dados não são
credenciais nem são sincronizados entre máquinas, e limpar os dados do site apaga
apenas a cópia local do navegador.

## Ponto de restauração do Windows

A aba Ponto de Restauração fornece instruções para criar manualmente um ponto
pela Proteção do Sistema do Windows. O aplicativo não consegue criar, consultar
ou validar pontos de restauração. Os tweaks disponíveis usam seu próprio diário
de reversão, que é persistido e relido/verificado pelo backend antes da mutação;
isso não substitui um ponto de restauração ou backup dos arquivos pessoais.
No host desktop, o botão da aba solicita abrir `SystemPropertiesProtection.exe`
por uma ação fixa do WebView2; em execução no navegador, a interface orienta a
abrir a tela pela pesquisa do menu Iniciar. Nenhum caminho ou argumento vem da
página.

## Fontes de telemetria e impacto por processo

`GET /api/v1/system/telemetry` retorna `frametime` com `available`, `source`,
`status`, `limitation`, `averageMs`, `p95Ms` e `samplesMs`. As fontes possíveis
são `rtss_shared_memory_v2` (buffer de frametime por PID na memória RTSS V2.5+),
`windows_etw_presentmon` (eventos reais `Present_Info` de
`Microsoft-Windows-DxgKrnl`) e `none`. Se nenhuma fonte fornece amostras, a
resposta não contém valores estimados: `averageMs`/`p95Ms` ficam `null`,
`samplesMs` fica vazio e `available` é `false`. Sem sessão manual,
`status` é `no_active_session`; captura ETW aguardando eventos é `warming_up`;
falhas ou ausência de fonte são `unavailable`.

### Hardware & Diagnóstico: dados reais e somente leitura

A aba consulta `GET /api/v1/diagnostics/upgrades` para hardware e avaliação, e
`GET /api/v1/system/telemetry` para amostras. Ambos são somente leitura; nenhum
controle dessa aba altera configuração do Windows. A interface não contém
séries de benchmark nem valores de hardware simulados. O aviso antigo que
classificava os gráficos/cenários como demonstrativos foi removido. A caixa de
telemetria, incluindo o resumo e o gráfico de frametime, foi movida para
“Ajustes extras” e está temporariamente oculta no front-end. O HTML e a lógica
de atualização permanecem para possível reativação; a interface ainda consulta
a telemetria em segundo plano no intervalo atual de um segundo. O gráfico só
recebe amostras retornadas por uma fonte real.

`HardwareReader` identifica o modelo da CPU pelo Registro ou WMI, núcleos e
cache L3 por `Win32_Processor`, memória instalada por `GlobalMemoryStatusEx`,
tipo de memória por `Win32_PhysicalMemory` e adaptadores por
`Win32_VideoController`. A capacidade de VRAM é lida da chave do driver de
vídeo no Registro de 64 bits, com WMI como alternativa limitada quando o valor
é representável e não ambíguo. Essas leituras não provam qual adaptador um jogo
está usando. Ausência, conflito ou falha permanece indisponível; não se infere
VRAM pelo nome do modelo.

O uso global de CPU usa `GetSystemTimes` e precisa de amostras sucessivas. Uso
dos motores gráficos e memória dedicada são consultados pelos contadores nativos
do Windows `GPU Engine` e `GPU Adapter Memory`, compatíveis com adaptadores
NVIDIA, AMD e Intel quando o driver expõe esses contadores. A utilização exibida
é a do motor mais ocupado, agregada entre processos; a memória é uma soma entre
adaptadores e não uma medição exclusiva do jogo. A temperatura do núcleo e a
indicação de proteção térmica podem vir do NVAPI fornecido pelo driver NVIDIA
instalado; essa leitura é somente leitura, opcional e não instala nem distribui
arquivos do fabricante. Não há integração ADLX ou IGCL. Temperatura de CPU e
latência L3/PMU continuam indisponíveis sem uma fonte Ring 3 compatível. A
captura de frametime usa RTSS Shared Memory V2 e, como fallback, ETW. A interface mostra
“Indisponível” e um motivo curto traduzido para cada dado sem fonte (por exemplo,
sessão manual necessária ou falta de fonte compatível); não substitui ausência
por zero ou estimativa.

Se o health check falhar ou uma chamada de diagnóstico não puder ser concluída,
a interface limpa os valores e recomendações anteriormente exibidos, marca o
backend como desconectado/indisponível e não usa cache ou cenários de exemplo
como substitutos. A avaliação de upgrades continua sem recomendações até haver
evidência suficiente e regras validadas.

O parser RTSS valida assinatura, versão, dimensões, PID, frescor e limites do
buffer antes de converter microsegundos para milissegundos. Quando RTSS não tem
amostra recente para o PID ativo, ETW é iniciado como fallback. ETW exige
permissão para criar a sessão de rastreamento; se o Windows negar, a limitação
é exposta e nenhuma medição é substituída por dado simulado. O K-OPT não injeta
DLLs nem instala hooks.

A identificação de adaptadores na resposta de hardware é um inventário do
Windows, não uma associação entre uma GPU e um processo. O K-OPT não declara
qual adaptador o jogo está usando sem uma fonte de telemetria que faça essa
associação.

Para obter frametime, cadastre o executável correto, habilite o monitor e inicie
uma sessão manual do jogo. O RTSS deve estar instalado e expondo Shared Memory
V2.5 ou posterior. Sem RTSS compatível, o fallback ETW depende da permissão do
Windows para iniciar uma sessão de rastreamento; se ela for negada, o painel
mostra indisponibilidade e o motivo retornado. A detecção de processo não
significa que a captura de quadros foi iniciada ou que o anti-cheat permite a
fonte.

A aba Hardware & Diagnóstico não tem cenários demonstrativos nem classificador
de gargalo. O resumo de frame pacing requer 30 tempos reais de quadro para
contar amostras acima do limiar `max(1,5 × mediana, mediana + 8 ms)`. P95 e
curva são exibidos somente com uma fonte real; a curva fica recolhida enquanto
não houver pelo menos duas amostras válidas e reaparece quando elas chegam. Uma
variação observada não identifica sua causa. Se o backend desconectar, os valores
e a curva são limpos e a interface informa a desconexão.

A telemetria de temperatura da CPU permanece indisponível: obter essa leitura
exigiria um driver Ring 0, fora do escopo atual. A interface informa esse motivo
em vez de mostrar uma estimativa. O card de temperatura da GPU só apresenta
valores fornecidos por uma fonte compatível; sem ela, mostra indisponibilidade.
O painel de latência/hit rate L3 por processo foi removido porque não existe
fonte de medição Ring 3 conectada. A capacidade de cache L3 identificada como
hardware não é essa métrica de telemetria e permanece separada.

A antiga aba Ring 0 foi substituída por “Ajustes extras”, apenas informativa e
sem controles ativos. Ela informa que eventuais recursos opcionais exigiriam
driver de terceiros e administrador e não fazem parte do K-OPT padrão. Nenhuma
integração de driver foi adicionada.

## Integração de tweaks

O contrato implementado e as limitações estão descritos em “Tweaks Windows
(Etapa 9)” acima. GameBar, plano de energia, HAGS e os dois ajustes limitados
por executável têm operações allowlisted; os demais identificadores
indisponíveis são recusados com motivo explícito. Alterações genéricas de
serviços/Registro não fazem parte da allowlist.

## Segurança e limitações

- Não exponha um serviço privilegiado sem autenticação, validação e lista
  permitida de operações.
- A leitura de processos/CPU é implementada em Ring 3, mas não certifica uma
  precisão universal, impacto desprezível, intervalo de atualização fixo,
  compatibilidade com anti-cheat ou suporte a toda configuração Windows x64.
- O K-OPT não inclui driver Ring 0 nem permite overclock/undervolting, alteração
  de PL1/PL2, interrupções, page tables, memória de processos, leitura de
  contadores/sensores via PMU ou acesso direto a PCIe/NVMe.
- O Modo Jogo atual não encerra nem suspende processos; suas ações ficam limitadas
  a prioridade e afinidade do jogo cadastrado, sem modificar processos secundários.
- Recursos que dependam de hardware, drivers, permissões ou do sistema
  operacional devem indicar indisponibilidade e reportar erros reais, em vez
  de apresentar valores simulados como medições.
