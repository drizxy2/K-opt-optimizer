# AI Change Log

Registro cronológico de mudanças feitas com assistência de IA. Cada nova tarefa
deve acrescentar uma entrada no início desta seção, sem reescrever entradas
anteriores. Registrar somente fatos verificados: escopo, arquivos, validações e
limitações conhecidas.

## 2026-10-17 — Workspace e destino dos releases

- **Fonte de trabalho:** documentado `D:\APPS\git` como base do código-fonte e
  repositório Git. A pasta `D:\APPS\git\releases` é o destino de novos pacotes
  e permanece fora do controle de versão.
- **Histórico de pacotes:** os artefatos históricos copiados do antigo `dist`
  estão em `D:\APPS\git\releases\K-OPT`. `RELEASES.md` distingue a última
  publicação pública documentada (`0.1.1 alpha`, GitHub) do pacote local de
  teste mais recente (`1.1.0-test` portátil, extraído em 2026-10-17).
- **Script e documentação:** `scripts\publish-win-x64.cmd` agora direciona ZIPs
  e instaladores para `releases`; `API.md`, `Plan.md`, `.clinerules\estrutura.md`
  e `RELEASES.md` registram os caminhos e a distinção entre publicação e teste.
- **Validação:** regra de ignore existente para `releases/` conferida; nenhuma
  publicação foi executada nesta alteração.

## 2026-10-17 — Espaçamento e distribuição da aba Tweaks

- **Layout:** os avisos da aba foram agrupados num container com `gap: 10px`
  e espaço de 18 px antes dos cartões; o cartão de ajustes avançados usa a
  largura das duas colunas e distribui seus controles em duas colunas internas
  no desktop. Em viewport estreito, os controles voltam a uma coluna. O grid
  principal usa 16 px de intervalo.
- **Teste:** adicionado teste de regressão para agrupamento e breakpoints. Os
  28 testes JavaScript passaram, assim como `node --check` nos módulos
  alterados. No navegador local, em 1440 px o cartão avançado mediu 1335 px
  com duas colunas; em 390 px a página permaneceu sem overflow horizontal e
  as grades ficaram em uma coluna.
- **Limite:** validação visual foi feita no navegador sem API; nenhum ajuste
  do Windows foi aplicado.

## 2026-10-17 — MSI de teste 1.1.0

- **Pacote:** regenerado `dist\test\KOpt-Test-Setup-x64.msi` das fontes atuais
  usando `.\scripts\publish-win-x64.cmd msi-test` com
  `KOPT_PRODUCT_VERSION=1.1.0`.
- **Verificação:** publish self-contained do host/backend/serviço e build WiX
  concluídos; 0 warnings e 0 erros. A tabela `Property` do MSI confirma
  `ProductName=K-OPT Test` e `ProductVersion=1.1.0`. SHA-256:
  `7C7D7A49BEB2F9F4D6E585D5A0B30AD56FF888D2880231B3CCE5CFE483EA070F`.
- **Limite:** pacote não assinado e não instalado em conta externa; metadados
  e build não substituem o smoke test de instalação/execução em uma conta de
  teste.

## 2026-10-16 — Fechamento seguro da Etapa 3

- **Decisão por item:** os nove itens restantes do catálogo foram
  individualizados na API e retornam `available: false`, estado `unavailable` e
  motivo específico. Isso cobre TCP por interface, quatro ajustes de
  encerramento, dois valores globais GameDVR e aceleração do mouse. Nenhum deles
  executa escrita no Registro; `advanced-registry-tuning` segue sem aplicação
  em lote.
- **Documentação:** `API.md` registra o risco de escopo TCP, perda de dados no
  encerramento, conflito de política global GameDVR e impacto da aceleração do
  mouse. `Plan.md` registra a conclusão da etapa no escopo seguro e mantém a
  Etapa 4 pendente de solicitação explícita.
- **Interface:** normalizados dois textos globais DWORD para a descrição comum
  já traduzida, corrigindo o teste de nós de texto estático em 15 idiomas.
- **Validação:** `dotnet test .\backend\KOpt.sln --no-restore` — API: 239
  aprovados, 1 integração Windows opt-in ignorada; host: 78 aprovados.
  JavaScript: 23 testes aprovados e `node --check` passou em `i18n.js` e
  `tweaks.js`. Nenhum teste alterou o Registro real nem exibiu UAC.
- **Limite:** os IDs bloqueados são decisões fail-closed, não funcionalidades
  operacionais. As alegações de ganho do catálogo continuam sem validação
  empírica.

## 2026-10-16 — Família global DWORD da Etapa 3

- **Implementado:** adicionados controles individuais para
  `NetworkThrottlingIndex`, `SystemResponsiveness`, `GPU Priority` e `Priority`
  da tarefa MMCSS `Games`, `DisablePagingExecutive`, `PowerThrottlingOff`, os
  dois valores NTFS, `MouseDataQueueSize`, visibilidade de Core Parking e
  `Delivery Optimization DownloadMode`. `advanced-registry-tuning` permanece
  bloqueado como agregador; não existe ação em lote.
- **Segurança/reversão:** os IDs e valores são allowlisted tanto no backend
  quanto no helper do host. O backend lê o estado, salva e relê o snapshot
  DWORD antes da operação elevada, verifica a escrita e restaura valor/ausência
  original; UAC é solicitado sob demanda. Alterações exigem confirmação
  individual e a interface permite somente uma pendente.
- **Interface/documentação:** atualizados [index.html](./index.html),
  [js/tweaks.js](./js/tweaks.js), [js/app-data.js](./js/app-data.js),
  [API.md](./API.md) e [Plan.md](./Plan.md). Foram registrados limites
  documentados: `SystemResponsiveness` abaixo de 10 é tratado como 20 e MMCSS
  não usa `GPU Priority`. Ganhos não são alegados.
- **Testes:** API — 221 aprovados, 1 integração Windows opt-in ignorada;
  host — 78 aprovados; `tests/tweak-state-display.test.js` — 9 aprovados.
  Nenhum teste escreveu no Registro real ou exibiu UAC.
- **Pendente:** TCP por interface, tempos de encerramento/`AutoEndTasks`,
  configurações globais GameDVR de tela cheia e aceleração do mouse continuam
  fora do escopo operacional; a Etapa 3 não está concluída.

## 2026-10-16 — Primeiro ajuste individual da Etapa 3

- **Implementado:** `win32-priority-separation` lê
  `HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl` na visão de 64 bits,
  informa o valor observado e permite escolher somente `0x26` ou `0x2A`.
  Quando o valor não corresponde a uma opção, a UI inicia em `0x26`; cada
  alteração exige confirmação individual e envia o valor selecionado.
- **Segurança/reversão:** escrita restrita ao helper fixo do host WPF, com UAC
  sob demanda. O backend persiste e relê o snapshot original antes da mutação;
  restauração verifica presença e valor DWORD exatos. Cancelamento de UAC não
  remove backup usado e não relata sucesso. Recuperação interrompida mantém o
  backup e bloqueia a inicialização se a restauração não for confirmada.
- **Interface/documentação:** o cartão identifica escopo global, exigência de
  reinicialização e ausência de ganho comprovado; atualizados os textos dos
  15 idiomas, `API.md` e o estado incremental da Etapa 3 em `Plan.md`.
- **Testes:** backend API — 217 aprovados, 1 teste Windows opt-in ignorado;
  host — 62 aprovados; JavaScript — 21 aprovados, incluindo status, seletor,
  valor enviado e tradução.
- **Limite de validação:** os testes usam adapters falsos e validam o contrato
  do helper; não houve escrita no Registro real nem teste manual do UAC. A Etapa
  3 segue aberta; nenhum ajuste seguinte foi iniciado.

## 2026-10-15 — Consolidação da lista da Etapa 3 e prevenção de aplicação em lote

- **Plano autoritativo:** atualizado `Plan.md` na raiz com a decisão de expor
  cada ajuste como controle individual, sem aplicação em lote, e com as opções
  confirmadas: `Win32PrioritySeparation` `0x26`/`0x2A`,
  `SystemResponsiveness` `0`/`10`/`20` (padrão `20`) e
  `HungAppTimeout=2000` ms. O texto original do catálogo foi preservado.
- **Verificação técnica:** a documentação oficial do
  [MMCSS no Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service)
  esclarece que `SystemResponsiveness` abaixo de 10 é tratado como 20 e que
  `GPU Priority` ainda não é usado. A UI/plano não devem prometer esses efeitos.
- **Interface:** `js/tweaks.js` agora bloqueia a ação “Aplicar ajuste” quando
  mais de um tweak está pendente e só envia uma operação por confirmação.
  `tests/tweak-state-display.test.js` cobre esse comportamento.
- **Validação:** `node --test .\tests\tweak-state-display.test.js` passou
  (6/6).
- **Pendente:** isto não conclui a Etapa 3. Os ajustes do catálogo ainda não
  foram todos implementados como operações allowlisted, nem foi criado o
  conjunto completo de controles/seletores; a auditoria e a implementação
  devem continuar antes de iniciar outra etapa do plano.

## 2026-10-15 — MSI de teste isolado após solicitação de mídia antiga

- **Relato:** ao abrir o MSI 1.0.9 normal, o usuário recebeu mensagem de que a
  versão não era válida e foi solicitado localizar a mídia 1.0.8. O MSI normal
  compartilha o `UpgradeCode` da linha 1.x, portanto o Windows Installer pode
  tratá-lo como major upgrade de uma instalação registrada nessa identidade.
- **Correção para teste:** adicionado o modo
  `.\scripts\publish-win-x64.cmd msi-test`. Ele constrói MSI com nome,
  `UpgradeCode` e diretório `K-OPT Test` exclusivos; a versão normal MSI não
  muda sua identidade. Pacote criado:
  `dist\test\KOpt-Test-Setup-x64.msi`, ProductVersion 1.0.9.
- **Verificação:** build WiX terminou com zero warnings/erros. O MSI declara
  `ProductName=K-OPT Test`, `UpgradeCode={9F9B56EA-9F8D-45D5-A0D5-EA0FF91C2F4D}`
  (diferente da linha oficial) e contém host, backend, serviço e assets. A
  extração administrativa por Windows Installer terminou com código 0 e os
  binários essenciais foram verificados; os arquivos temporários de validação
  foram removidos. SHA-256:
  `3E23CA7CC5AD285702D69B3361F74C7FBC1EF4FFA477A3379B3D562717B10B02`.
- **Limites:** o MSI não tem assinatura Authenticode. A extração administrativa
  verifica a estrutura/payload, mas não substitui a instalação na conta de
  teste. Não foi possível identificar nesta máquina qual registro de produto ou
  operação de manutenção originou o pedido por mídia 1.0.8.

## 2026-10-15 — Simplificação da lista de GPUs na interface

- **Interface:** removidos os rótulos numerados `Adaptador 1/2` da aba
  Hardware & Diagnóstico. O primeiro adaptador é exibido somente pelo nome;
  os nomes seguintes usam `Identificada: <nome>`, e as linhas de VRAM mantêm a
  mesma ordem. A origem continua sendo a enumeração do Windows; o texto não
  afirma qual adaptador o jogo está usando.
- **Tradução/testes:** o novo prefixo foi traduzido nos 15 idiomas. O teste de
  cenário híbrido verifica uma GPU dedicada primeiro e o adaptador integrado
  identificado abaixo, sem alegar qual está ativo no jogo.
- **Arquivos:** `diagnostics.js`, `i18n.js`, `upgrade-assessment.test.js`,
  `API.md` e este registro.
- **Validação:** `node --test .\tests\*.test.js` passou com 17 testes e
  `node --check` passou nos módulos JavaScript alterados. Para testar essa
  interface, também foi gerado `dist\releases\1.0.9\KOpt-Setup-x64.msi`;
  build WiX passou com zero warnings/erros, metadados `ProductVersion` e
  executáveis/assets foram conferidos. SHA-256:
  `4D47DFBFE3CEB09C9328F09E647793ED1C5F5C90CDE1F1CA8B50153BC911180B`.
- **Limitação:** a implementação não classifica hardware como integrado ou
  dedicado; ela preserva a ordem fornecida pelo Windows.

## 2026-10-15 — MSI 1.0.8 para teste privado

- **Pacote:** gerado `dist\releases\1.0.8\KOpt-Setup-x64.msi` pelo fluxo
  existente `scripts\publish-win-x64.cmd msi`, com as fontes atuais do
  workspace. Versão definida somente para este build: `1.0.8`; identidade MSI
  mantém o `UpgradeCode` da linha 1.x.
- **Verificação:** build WiX 7 terminou com zero warnings/erros. A consulta da
  base MSI confirmou `ProductVersion` 1.0.8 e presença de `KOpt.Desktop.exe`,
  `KOpt.Api.exe`, `KOpt.TimerService.exe`, `index.html` e `diagnostics.js`.
  SHA-256:
  `2190D3D1AC5A7F834778DC631E601FF7EECDE08ECC016B1FED9734469BEB4DAF`.
- **Limites:** MSI sem assinatura Authenticode. Não foi instalado nem executado
  na conta de teste; requer validação manual nessa conta e runtime WebView2
  Evergreen instalado. `RELEASES.md` identifica o pacote como teste privado,
  não release pública.

## 2026-10-15 — Inventário de adaptadores gráficos

- **Implementado:** a API agora inclui a lista `gpus`, com cada adaptador
  enumerado pelo Windows e sua própria leitura/status de VRAM. Adaptadores
  repetidos pelo mesmo PNP Device ID são deduplicados; não se escolhe GPU pelo
  nome nem se encerra a enumeração ao encontrar uma marca/modelo discreto. O
  campo singular `gpu` permanece por compatibilidade e representa apenas o
  primeiro adaptador enumerado.
- **Interface:** a aba Hardware & Diagnóstico mostra todos os adaptadores e
  capacidades em linhas separadas, sem rotulá-los como integrados/dedicados
  quando o Windows não fornece essa classificação. Também informa que o
  adaptador usado pelo jogo não foi identificado; inventário de hardware não é
  apresentado como telemetria por processo.
- **Documentação/testes:** `API.md` descreve o novo campo e seus limites.
  `ContractTests.cs` verifica estrutura da lista e `upgrade-assessment.test.js`
  cobre um cenário com adaptador integrado e dedicado, mantendo explícita a
  GPU não identificada da sessão. Textos novos foram traduzidos nos 15 idiomas.
- **Arquivos:** `Contracts.cs`, `HardwareReader.cs`,
  `UpgradeAssessmentService.cs`, `ContractTests.cs`, `index.html`,
  `app-state.js`, `diagnostics.js`, `i18n.js`, `style.css`,
  `upgrade-assessment.test.js`, `API.md` e este registro.
- **Validação:** `dotnet test .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj
  --no-restore` passou com 207 testes aprovados e 1 teste Windows opt-in
  ignorado; `node --test .\tests\*.test.js` passou com 17 testes; `node --check`
  passou nos três módulos JavaScript alterados.
- **Limitação:** associação da GPU efetivamente usada por cada jogo exige uma
  fonte de telemetria que relacione processo e adaptador. Esta mudança não
  implementa tal coleta e não afirma que uma GPU seja primária, integrada ou
  dedicada.

## 2026-10-15 — Etapa 4: leitura consistente da VRAM

- **Implementado:** a leitura da capacidade de VRAM agora associa o dispositivo
  Plug and Play à entrada correspondente do driver gráfico e aceita os formatos
  DWORD/QWORD/buffer suportados pelo Registro. O WMI é apenas fallback para um
  valor representável; seu sentinel de 32 bits não é tratado como capacidade.
  Entradas de driver conflitantes produzem estado `ambiguous` sem estimativa ou
  substituição. A resposta inclui `vramSource`, e a interface apresenta a origem
  ou informa quando o valor é inconclusivo.
- **Documentação:** `API.md` descreve os estados/fontes da VRAM e corrige a
  descrição antiga de frametime: a captura RTSS V2/ETW já existe, mas exige
  sessão manual e uma fonte/permissão compatível. GPU/VRAM utilizada,
  temperatura e L3 por processo continuam indisponíveis.
- **Arquivos:** `HardwareReader.cs`, `Contracts.cs`, `HardwareReaderTests.cs`,
  `ContractTests.cs`, `diagnostics.js`, `i18n.js`,
  `upgrade-assessment.test.js`, `API.md` e este registro.
- **Validação:** `dotnet test .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj
  --no-restore` passou com 207 testes aprovados e 1 teste Windows opt-in
  ignorado; `node --test .\tests\*.test.js` passou com 16 testes e `node --check`
  passou nos módulos JavaScript alterados. A suíte focada de contrato, VRAM e
  amostragem passou com 28 testes. Nenhuma configuração real do Registro foi
  alterada.
- **Limitação:** a implementação não foi validada em uma máquina RTX 3070
  nesta execução; valores ambíguos ou não confiáveis continuam indisponíveis
  em vez de serem adivinhados. Não foi validada uma captura real de frametime
  com jogo/RTSS ou ETW nesta etapa.

## 2026-10-15 — Etapa 3: avaliação individual do catálogo de Registro

- **Implementado:** `visual-effects-performance` agora é um ajuste independente
  do perfil do usuário atual. O backend consulta o `VisualFXSetting` como DWORD,
  captura o valor original antes da alteração, verifica a gravação e restaura
  existência/tipo/conteúdo do snapshot ao desativar ou recuperar o estado.
  A interface agora expõe esse controle experimental com confirmação e sem
  promessa de ganho em jogos.
- **Catálogo recebido:** `high-performance-gpu` e
  `disable-fullscreen-optimizations` já são operacionais somente por executável
  cadastrado e caminho completo; nenhuma configuração global foi habilitada.
  `advanced-registry-tuning` permanece `pending_validation` como agregador, e
  não aplica os valores listados em lote.
- **Mantidos bloqueados:** os demais candidatos de Registro permanecem fora da
  allowlist de mutação. Incluem-se alterações globais de escalonamento/MMCSS,
  rede TCP por interface, paginação/power-throttling, tempos de desligamento,
  NTFS, fila do mouse/reinicialização, core parking e Delivery Optimization.
  Para eles, escopo amplo, efeitos colaterais, suporte variável, necessidade de
  reinicialização ou falta de benefício verificável não justificam operação
  automática neste estágio. As alegações de ganho fornecidas não foram
  consideradas evidência.
- **Arquivos:** `WindowsTweakManager.cs`, `WindowsTweakManagerTests.cs`,
  `index.html`, `js/app-data.js`, `js/tweaks.js`, `js/i18n.js`, `API.md` e
  este registro.
- **Validação:** build da API passou sem avisos/erros; `dotnet test
  .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj --no-restore` passou com 197
  testes aprovados e 1 teste Windows opt-in ignorado. `node --test
  .\tests\*.test.js` passou com 16 testes; `node --check` passou nos módulos
  JavaScript alterados. Os testes usam adapters falsos; não houve escrita real
  no Registro do Windows.

## 2026-10-15 — Etapa 2: solicitação persistente de temporizador

- **Comportamento:** o switch de 1 ms saiu do ciclo da sessão de jogo e agora
  controla a API `GET/PUT /system/timer-resolution`. Um serviço Windows separado
  persiste a intenção em `%ProgramData%\KOpt\TimerService\timer-resolution.json`, inicia com
  o Windows e retoma a solicitação quando habilitada. Os scripts de instalação
  e remoção exigem execução como Administrador; desativar o switch solicita a
  liberação. O host e o backend de interface podem encerrar sem encerrar o
  serviço.
- **Limitação importante:** `timeBeginPeriod` não garante resolução global
  desde Windows 10 2004 e não garante efeito em jogos executados em outro
  processo. A resposta confirma somente que o serviço mantém sua própria
  solicitação, sem alegação de benefício de desempenho. Não foi instalado nem
  iniciado o serviço real durante os testes.
- **Falhas:** a API responde 503 se o serviço não estiver disponível ou se ele
  não confirmar a operação. A interface bloqueia o switch quando não consegue
  consultar o serviço e apresenta instrução de instalação. A liberação da lease
  pode ser repetida se `timeEndPeriod` falhar; o encerramento do processo do
  serviço também encerra a solicitação mantida por ele.
- **Arquivos:** novo projeto `backend/KOpt.TimerService`, rotas e cliente HTTP
  de temporizador, switch na aba Tweaks, scripts de instalação/remoção,
  empacotamento x64, testes de endpoint e documentação `API.md`.
- **Validação:** `dotnet test .\backend\KOpt.sln` passou com 188
  testes da API e 49 do host; 1 teste Windows opt-in foi ignorado. O serviço
  compilou sem avisos/erros e a publicação self-contained Windows x64 foi
  gerada. `node --test .\tests\*.test.js` passou com 16 testes; `node --check`
  passou nos módulos JavaScript alterados. Testes reais de instalação,
  inicialização do serviço e funcionamento do temporizador continuam pendentes.

## 2026-10-15 — Etapa 1: abertura do Ponto de Restauração e estado dos ajustes

- **Proteção do Sistema:** o botão não tinha handler no front-end, portanto
  nunca enviava a ação IPC já permitida pelo host. Foi ligado a
  `openSystemProtection`; o host agora resolve o executável dentro da pasta de
  sistema do Windows e apresenta erro explícito se não existir ou não iniciar.
  Em execução fora do host desktop, a interface orienta abrir a ferramenta
  manualmente. A allowlist, validação exata de origem e schema IPC não foram
  afrouxados.
- **Estados:** o HAGS sem `HwSchMode` permanece sem configuração explícita e
  em estado visual neutro; o texto agora informa que o comportamento padrão é
  decidido pelo Windows/driver, sem afirmar ativo/desativado. O botão foi
  renomeado para atualizar também o estado do Modo de Jogo, pois a consulta já
  carrega ambos.
- **Registro avançado:** o usuário forneceu alvos e valores específicos para
  avaliação (escalonamento CPU/MMCSS, rede TCP, paginação do kernel,
  power-throttling, desligamento, NTFS, fullscreen/Game DVR, efeitos visuais,
  mouse, core parking e Delivery Optimization). O estado da opção agora é
  `pending_validation`, não “não aplicável” nem descartado como um alvo
  genérico não especificado. Nenhuma alteração foi habilitada ou aplicada:
  cada alvo requer revisão individual de escopo, compatibilidade, elevação,
  reinicialização, efeitos colaterais, backup/restauração e evidência. As
  alegações de ganho recebidas não foram tratadas como comprovadas.
- **Arquivos:** `script.js`, `desktop/KOpt.Desktop/MainWindow.xaml.cs`,
  novo `desktop/KOpt.Desktop/SystemProtectionLauncher.cs`,
  novo `desktop/KOpt.Desktop.Tests/SystemProtectionLauncherTests.cs`,
  `backend/KOpt.Api/Services/WindowsTweakManager.cs`,
  `backend/KOpt.Api.Tests/WindowsTweakManagerTests.cs`,
  `backend/KOpt.Api.Tests/TestApiFactory.cs`, `js/tweaks.js`,
  `js/i18n.js`, `index.html`, `tests/tweak-state-display.test.js` e `API.md`.
- **Validação:** `dotnet test .\backend\KOpt.Api.Tests\KOpt.Api.Tests.csproj
  --no-restore` passou (186 aprovados, 1 teste Windows opt-in ignorado);
  `dotnet test .\desktop\KOpt.Desktop.Tests\KOpt.Desktop.Tests.csproj
  --no-restore` passou (49 aprovados); `node --test .\tests\*.test.js` passou
  (16 aprovados); `node --check` passou em `script.js`, `js/tweaks.js` e
  `js/i18n.js`. Não foi possível executar o clique visual no host instalado
  neste passo; o contrato IPC e a preparação do caminho de execução foram
  cobertos por testes.
- **Próxima etapa:** temporizador global de 1 ms. A análise do catálogo
  avançado do Registro fica na Etapa 3 e não autoriza aplicar em lote seus
  valores.

## 2026-10-15 — Diagnóstico dos logs do teste externo 1.0.7

- **Backend/host:** os sete logs enviados foram legíveis. Todos mostram o host
  iniciando e encerrando normalmente; os backends iniciam o loop de telemetria
  e o monitor de processos e ligam em `127.0.0.1`. O log mais recente aponta
  para a instalação independente `K-OPT 1.x`, confirma o registro de
  consentimento 1.1 e não contém falhas de inicialização ou exceções HTTP.
- **HAGS:** uma tentativa anterior no produto instalado em `K-OPT` falhou com
  Win32 1260: política de grupo bloqueou a execução elevada do helper
  `KOpt.Desktop.exe`. O backend manteve o backup porque não confirmou a
  reversão. Não contornar a política nem repetir elevação; testar somente com
  administrador autorizado e política permitindo o helper.
- **Plano de energia:** o diário atual contém snapshot original do ajuste
  `high-performance-power-plan`; a consulta somente leitura `powercfg
  /getactivescheme` retornou o GUID oficial de Alto desempenho. Isso confirma
  que esse ajuste não está globalmente sem efeito, embora não substitua um
  teste de desativação/restauração.
- **Monitoramento:** as preferências presentes no perfil de teste registram
  `monitorEnabled: true`, jogo `jogo.exe` e nenhum caminho associado em
  `gameExecutablePaths`. Se `jogo.exe` for apenas um nome de exemplo e não o
  nome real do processo em execução, a detecção de sessão não encontrará o
  jogo. O inventário pode continuar lendo processos independentemente disso.
  Nenhum log registra falha de enumeração de processos; como respostas HTTP
  bem-sucedidas não são registradas, os logs sozinhos não comprovam que a
  interface recebeu/exibiu os snapshots corretamente.
- **Disponibilidade esperada:** ajustes experimentais permanecem bloqueados
  por projeto; `high-performance-gpu` e
  `disable-fullscreen-optimizations` exigem cadastrar o caminho completo do
  executável do jogo. O helper de HAGS pode ser impedido pela política da
  máquina. Esses estados não significam falha de todos os ajustes.
- **Limitação e próximo diagnóstico:** o log mais recente registra também que
  entradas de preferências fora do contrato foram descartadas na leitura. O
  arquivo persistido depois foi normalizado; a entrada original inválida não
  pôde ser identificada após a gravação. Se a interface ainda mostrar
  “indisponível” para inventário ou sessão, coletar uma captura do texto exato
  de estado/erro e um log novo da mesma execução; não limpar os diários nem
  alterar o Registro durante o diagnóstico.

## 2026-10-15 — MSI 1.0.7 independente da instalação 1.0.6

- **Decisão:** o usuário escolheu instalar versões lado a lado, sem alterar a
  1.0.6. A linha MSI `K-OPT 1.x` passa a ter `UpgradeCode` próprio
  (`{06F76114-FED2-4DE2-8DAE-FA277DAD164C}`), diretório `K-OPT 1.x`, atalhos
  próprios e marcadores de Registro sob `Software\K-OPT\1.x`. O MSI mantém
  MajorUpgrade somente dentro desta nova família para atualizações futuras.
- **Compatibilidade:** o MSI 1.0.7 anterior, que compartilhava a família MSI
  da 1.0.6, foi preservado em
  `dist\archive\superseded-msi\1.0.7-pre-isolation`. O pacote regenerado é um
  produto MSI separado e não precisa do MSI 1.0.6 para instalar. Dados de
  usuário em `%LOCALAPPDATA%\KOpt` continuam compartilhados.
- **Arquivos:** `installer\KOpt.Installer\KOpt.Installer.wxs`,
  `API.md`, `RELEASES.md`, instruções e MSI em `dist\releases\1.0.7`.
- **Validação:** build Release/self-contained e WiX concluído com 0 warnings e
  0 erros; a extração administrativa do MSI terminou com código 0 e retornou
  767 arquivos. O MSI declara `ProductVersion` `1.0.7`, `ProductName`
  `K-OPT 1.x`, ProductCode `{E3978D2B-BC47-4C55-91D6-F7AF49414033}` e
  UpgradeCode `{06F76114-FED2-4DE2-8DAE-FA277DAD164C}`, diferente do MSI
  1.0.6 (`{D3C57D9B-24A8-4A8F-B77B-DA54C318E4AF}`). Foram conferidos diretório
  padrão `K-OPT 1.x`, quatro atalhos com nome `K-OPT 1.x` e 770 componentes
  com IDs únicos, sem GUID de componente compartilhado com o MSI 1.0.6. O
  `Upgrade` table contém somente o UpgradeCode próprio da linha 1.x. O SHA-256
  do MSI é
  `F69A44D70AC64A0ADDB92451C37AD6DA4322AABCB1F34A86479D6942453D78F0` e
  confere com `SHA256SUMS.txt`.
- **Limitação:** não foi instalado no computador que contém a 1.0.6; o teste
  de coexistência e primeira execução em outra conta ainda precisa ser feito.

## 2026-10-15 — MSI 1.0.7 com melhorias atuais por jogo

- **Alterações:** gerado o MSI `1.0.7` a partir do workspace atual pelo fluxo
  Release/self-contained, minificação dos assets web e ofuscação configurada.
  O pacote inclui o código atual dos ajustes por executável, os testes e as
  traduções do workspace. O MSI `1.0.6` foi mantido intacto. A versão padrão
  do script de publicação e do projeto WiX passou para `1.0.7`; `API.md`,
  `RELEASES.md` e as instruções do novo pacote foram atualizados.
- **Distribuição:** `dist\releases\1.0.7\KOpt-Setup-x64.msi`,
  `INSTRUCOES-INSTALACAO.txt`, `LICENSE.txt` e `SHA256SUMS.txt`.
  SHA-256: `33D4BBF2BA03023EDE1DD26622415637014E185DF7E70E029829B11DF6EDACCF`.
- **Validação:** `dotnet test .\backend\KOpt.sln --no-restore` passou com
  185 testes da API aprovados, 1 teste Windows opt-in ignorado e 46 testes do
  host aprovados; `node --test` passou com 15/15. A publicação MSI terminou
  com 0 warnings/erros. A base MSI declara versão `1.0.7`; sua tabela de
  arquivos inclui host, backend e assets web, incluindo `index.html` e
  `i18n.js`. Os assets Release publicados contêm os controles/IDs por jogo.
- **Limitações:** a suíte automatizada usa adapters simulados para testar
  alterações do Windows; nenhum Registro real foi alterado. Não foi feito
  smoke test manual da instalação/execução nem da aplicação/restauração dos
  ajustes em outro Windows. O MSI não tem assinatura Authenticode. O MSI
  `1.0.6` não foi substituído.
- **Arquivos:** `scripts\publish-win-x64.cmd`,
  `installer\KOpt.Installer\KOpt.Installer.wixproj`, `API.md`,
  `RELEASES.md` e os materiais de `dist\releases\1.0.7`.

### Auditoria de conteúdo do MSI 1.0.6 contra 1.0.7

- **Método:** os dois MSI foram extraídos como imagens administrativas para
  pastas temporárias (sem instalação) e os arquivos do payload foram
  comparados por caminho relativo e SHA-256.
- **Resultado:** cada pacote contém 766 arquivos no payload; não há arquivos
  adicionados ou removidos e 756 têm conteúdo idêntico. Dez arquivos foram
  atualizados: `backend\KOpt.Api.dll`, `KOpt.Desktop.dll`,
  `web\index.html`, `web\js\api-client.js`, `web\js\app-data.js`,
  `web\js\game-mode.js`, `web\js\i18n.js`, `web\js\preferences.js`,
  `web\js\tweaks.js` e `web\style.css`.
- **Continuidade observada:** os identificadores dos tweaks já presentes na
  interface 1.0.6 (`high-performance-power-plan`, `windows-game-mode`, `hags`,
  `telemetry-service-pause` e `advanced-registry-tuning`) continuam no HTML do
  1.0.7; o módulo de tweaks 1.0.7 também mantém os controles existentes e
  inclui os novos `high-performance-gpu` e
  `disable-fullscreen-optimizations`, associados a executáveis.
- **Conclusão e limite:** a comparação confirma que o payload não perdeu
  arquivos e que os identificadores funcionais verificados foram mantidos.
  Como os assemblies do backend e do host e os recursos web mudaram, isso não
  prova equivalência comportamental completa. A instalação/atualização do MSI
  e a execução real dos recursos continuam exigindo smoke test em Windows; os
  testes automatizados existentes usam adapters simulados para mutações do
  sistema.

### Diagnóstico anterior de pedido de mídia de origem (superado pelo MSI isolado)

- **Verificação histórica:** o MSI 1.0.6 e o build 1.0.7 anterior declaravam o
  mesmo `UpgradeCode` (`{D3C57D9B-24A8-4A8F-B77B-DA54C318E4AF}`). Ambos podiam
  ser extraídos pelo Windows Installer.
- **Resultado anterior:** a orientação de fornecer o MSI 1.0.6 não resolve o
  objetivo de distribuição independente. O MSI 1.0.7 foi regenerado com outra
  família, pasta e atalhos e não executa major upgrade da 1.0.6.
- **Arquivos:** `dist\releases\1.0.7\INSTRUCOES-INSTALACAO.txt` e
  `RELEASES.md`.
- **Limitação:** sem a captura/texto completo do erro e sem a máquina afetada,
  não foi possível confirmar a origem exata da mensagem anterior. A instalação
  e coexistência reais do MSI independente continuam pendentes.

## 2026-10-15 — Organização de releases e artefatos

- **Organização:** o pacote portátil atribuído pelo desenvolvedor ao GitHub
  `0.1.1 alpha` foi separado em `dist\releases\0.1.1-alpha\github-portable`.
  O MSI `1.0.6` e seus arquivos de distribuição foram agrupados em
  `dist\releases\1.0.6`. O guia antigo que identifica MSI `1.0.0`, ZIPs
  históricos sem versão confirmada e dados locais do WebView2 foram separados
  em categorias de arquivo.
- **Deduplicação:** quatro cópias do MSI tinham SHA-256 idêntico; foi mantida
  uma cópia de distribuição no pacote `1.0.6`. As cópias em `installer\bin` e
  `installer\obj` permanecem como saídas geradas do build. As seis cópias
  expandidas de ZIPs históricos foram comparadas arquivo a arquivo: não havia
  arquivos do pacote ausentes ou diferentes; dados extras eram somente perfis
  WebView2, preservados em `dist\archive\local-runtime-data`. Mantiveram-se os
  seis ZIPs.
- **Build e documentação:** `scripts\publish-win-x64.cmd msi` agora coloca o
  MSI em `dist\releases\<ProductVersion>\`, mantendo a versão padrão `1.0.6`;
  `API.md` e `RELEASES.md` documentam o caminho e a separação.
- **Limitações:** o README do pacote portátil confirma que é distribuição do
  GitHub, mas não declara `0.1.1 alpha`; seus metadados internos indicam
  `1.0.0.0`. A classificação `0.1.1 alpha` é a fornecida pelo desenvolvedor,
  não uma verificação independente do binário. O código-fonte na raiz foi
  mantido no lugar e não foi confirmado como fonte exata de nenhum release.
- **Validação:** hashes dos quatro MSI conferidos antes da consolidação; a
  cópia mantida continua com SHA-256
  `D068A81FBDE7FB53E273D4DC08206ADC2B983E38CE0B365F9F1B85E5DFBABC57`.
  A comparação de cada ZIP com seu diretório expandido confirmou que os
  arquivos de release eram idênticos e que arquivos adicionais pertenciam
  somente aos perfis WebView2. Não foi reconstruído o MSI, pois a
  correspondência do código-fonte com a versão publicada não foi estabelecida.
- **Arquivos:** `RELEASES.md`, `API.md`,
  `scripts\publish-win-x64.cmd`, `AI_CHANGELOG.md` e os diretórios de artefatos
  reorganizados em `dist\`.

## 2026-10-14 — Validação dos ajustes por jogo e traduções estáticas

- **Alterações:** completadas as traduções estáticas dos controles de
  temporizador de sessão e de ajustes por executável nos 14 idiomas além do
  português. As chaves das quatro cláusulas de licença foram alinhadas ao texto
  atual do `index.html`, preservando traduções correspondentes.
- **Validação:** `node --check .\js\i18n.js` passou; `node --test` passou com
  15 testes aprovados e 0 falhas, incluindo a verificação de todos os textos
  estáticos em todos os idiomas suportados. A validação backend já executada
  nesta etapa passou com 185 testes da API e 46 do host; 1 teste Windows opt-in
  foi ignorado. Nenhuma alteração real no Registro foi executada.
- **Arquivos:** `js\i18n.js`, além dos arquivos backend, testes, interface e
  `API.md` listados na entrada imediatamente anterior desta etapa.

## 2026-10-14 — Ajustes experimentais e temporizador de sessão

- **Alterações:** adicionadas operações individuais para desativar Game DVR e
  limitar apps em segundo plano no perfil atual, com estado observado, snapshot
  persistente e restauração após encerramento inesperado. O backend usa um
  marcador de execução e recupera os snapshots antes de aceitar requisições;
  falha nessa recuperação mantém o serviço fechado. `system-timer-resolution`
  solicita 1 ms somente durante uma sessão manual quando a preferência está
  ativada, e libera a solicitação ao encerrar a sessão. A interface informa
  que não há ganho comprovado e que o timer pode aumentar o consumo de energia.
- **Limites:** os ajustes HKCU podem afetar recursos do Windows e não alegam
  melhoria de desempenho. A solicitação de timer é temporária e não persiste
  após a sessão ou o encerramento do processo. GPU preferencial, otimizações
  de tela cheia, efeitos visuais e os demais mecanismos sem escopo/estado/
  reversão verificáveis continuam bloqueados. Testes usam adapters falsos;
  nenhuma alteração real do Registro ou do temporizador do Windows foi feita.
- **Validação:** `dotnet test .\backend\KOpt.sln --no-restore` passou com 167
  testes da API e 46 do host; 1 teste Windows opt-in foi ignorado. Testes
  direcionados de persistência entre reinicializações e temporizador desativado
  por padrão também passaram. `node --check` passou em todos os módulos
  JavaScript de `js\` e em `script.js`.
- **Arquivos:** `backend\KOpt.Api\Services\WindowsTweakManager.cs`,
  `backend\KOpt.Api\Services\ExperimentalTweakRecoveryService.cs`,
  `backend\KOpt.Api\Services\TimerResolutionController.cs`,
  `backend\KOpt.Api\Services\GameSessionMonitor.cs`,
  `backend\KOpt.Api.Tests\TestApiFactory.cs`,
  `backend\KOpt.Api.Tests\WindowsTweakManagerTests.cs`,
  `backend\KOpt.Api.Tests\ExperimentalTweakRecoveryServiceTests.cs`,
  `backend\KOpt.Api.Tests\GameSessionMonitorTests.cs`, `js\app-data.js`,
  `js\game-mode.js`, `js\tweaks.js`, `js\i18n.js`, `index.html` e `API.md`.

## 2026-10-14 — Estado observado do Modo de Jogo e controle do DiagTrack

- **Alterações:** o Modo de Jogo passa a refletir `AllowAutoGameMode` como
  observado no Windows, mesmo quando a configuração veio de fora do K-OPT; é
  possível desligá-lo após persistir e verificar um snapshot para restauração.
  DiagTrack ganha consulta de estado e operação fixa pelo helper elevado do
  host, com backup de modo de inicialização/execução, confirmação de resultado
  e restauração. A operação limita-se ao serviço `DiagTrack`, usa APIs do SCM e
  respeita bloqueios efetivos do Windows sem fallback. A UI distingue estados
  observados, ausência de backup de origem e falhas; remove rótulo genérico e
  enganoso de Política de Grupo para `advanced-registry-tuning`.
- **Segurança/limites:** se DiagTrack já estiver pausado fora do K-OPT, sem
  snapshot anterior, não há restauração oferecida. Pausar DiagTrack não equivale
  a desligar toda telemetria do Windows. Não se contornam GPO, ACLs ou UAC; não
  se presume disponibilidade só pela edição Home/Pro. O K-OPT não cria nem
  verifica pontos de restauração.
- **Validação:** `dotnet test .\backend\KOpt.sln --no-restore` passou com 158
  testes da API e 46 do host; 1 teste de integração Windows opt-in foi
  ignorado. `node --test .\tests\tweak-state-display.test.js` passou (3/3) e
  `node --check` passou nos módulos JavaScript alterados. A suíte de localização
  ainda falha no teste de textos estáticos por strings anteriores sem tradução
  em três idiomas; os testes de traduções dinâmicas/status passaram. Nenhuma
  operação real do serviço foi executada e o MSI não foi regenerado.

## 2026-10-14 02:23 -03:00 — Controle binário do HAGS e MSI 1.0.6

- **Alterações:** HAGS agora mostra um controle ligado/desligado baseado no
  estado observado no Registro, independentemente de o K-OPT ter feito a
  alteração. Quando `HwSchMode` está ausente, o backend retorna
  `inferred_disabled`; a interface mostra desativado conforme o padrão esperado
  do Windows e explica que isso não confirma o estado efetivo do driver.
  Ativar grava DWORD 2; desativar grava DWORD 1 ou restaura o snapshot original
  quando este já representa o estado desativado. O backup continua sendo
  persistido e verificado antes da elevação. Se a Política de Grupo bloquear o
  helper (Win32 1260), a falha é informada sem solicitar uma elevação adicional
  nem tentar contornar a política. `GET /tweaks` agora distingue estado HAGS
  observado de `rollbackBackupAvailable`.
- **Testes:** `dotnet test .\backend\KOpt.sln` passou com 155 testes da API e
  36 do host; 1 integração Windows opt-in foi ignorada. Testes de interface
  focados passaram (6/6), assim como `node --check` em todos os módulos.
  `node --test` completo ainda falha no teste de tradução de texto estático por
  textos preexistentes de Modo de Jogo, estado não aplicável e licença/EULA que
  não têm tradução para todos os idiomas; os textos novos do HAGS foram
  incluídos nas traduções. Nenhuma alteração real do Registro foi executada.
- **Pacote:** `.\scripts\publish-win-x64.cmd msi` gerou o MSI 1.0.6. Build
  Release passou sem warnings/erros e o passo Obfuscar terminou. A versão MSI e
  os arquivos do host, backend e web foram conferidos pela tabela File do
  Windows Installer. SHA-256:
  `D068A81FBDE7FB53E273D4DC08206ADC2B983E38CE0B365F9F1B85E5DFBABC57`.
  MSI copiado para `D:\Miguel\Area de trabalho\github fix` e conferido por hash.
- **Limitações:** não foi executada operação HAGS real/UAC nem smoke test em
  outro computador. O estado inferido é somente uma expectativa do padrão
  Windows; o valor do Registro não prova que o driver aplicou HAGS. O MSI segue
  sem assinatura Authenticode.
- **Arquivos:** `backend\KOpt.Api\Services\WindowsTweakManager.cs`,
  `backend\KOpt.Api\Models\WindowsTweaks.cs`,
  `backend\KOpt.Api.Tests\WindowsTweakManagerTests.cs`,
  `backend\KOpt.Api.Tests\TweaksEndpointTests.cs`,
  `desktop\KOpt.Desktop\HagsElevationHelper.cs`,
  `desktop\KOpt.Desktop.Tests\HagsElevationHelperTests.cs`, `js\tweaks.js`,
  `js\i18n.js`, `index.html`, `API.md`,
  `scripts\publish-win-x64.cmd` e
  `installer\KOpt.Installer\KOpt.Installer.wixproj`.

## 2026-10-10 01:13 -03:00 — Telemetria real e pacote externo

- **Alterações:** frametime agora usa RTSS Shared Memory V2 com fallback para
  ETW/PresentMon e expõe fonte/indisponibilidade em vez de fabricar amostras.
  Hardware & Diagnóstico calcula o resumo de frame pacing somente a partir de
  amostras reais; remove cenários e causas de gargalo simulados. A tabela de
  impacto mostra o snapshot real de processos (PID, CPU e memória) e mantém L3
  indisponível sem PMU/Ring 0. HAGS usa o helper elevado fixo do host, com UAC,
  backup e tentativa verificada de restauração. A documentação, instruções e
  modelo de relatório foram atualizados para refletir essas limitações.
- **Testes e pacote:** atualizados testes que ainda presumiam jogos padrão
  (agora ausentes por design). `dotnet test` passou com 137 testes da API e
  30 testes do host; 1 teste opt-in de ações de processo foi ignorado.
  `node --check` passou nos 9 arquivos JavaScript. Publicação self-contained
  Release win-x64 validada, com executáveis, WebView, instruções, relatório e
  PDBs. Os assets publicados foram comparados aos fontes por SHA-256. Novo
  pacote criado sem sobrescrever versões anteriores:
  `dist\kopt-teste-externo-telemetria-real.zip`. SHA-256:
  `A17A28C55960182428658CAD6D552EC220EBF7210703FA2BB6D57FFA2E7F1781`.
- **Limitações:** não foi realizado teste com RTSS ativo em jogo, captura ETW
  autorizada nem operação HAGS real via UAC. O valor HAGS no Registro não
  comprova que o driver aplicou a configuração; esse comportamento precisa de
  confirmação manual em Windows compatível. L3 por processo continua sem
  fonte.
- **Arquivos:** `backend\KOpt.Api\Services\FrameTimeTelemetrySource.cs`,
  `backend\KOpt.Api\Services\TelemetryService.cs`,
  `backend\KOpt.Api\Services\WindowsTweakManager.cs`,
  `desktop\KOpt.Desktop\HagsElevationHelper.cs`, `js\diagnostics.js`,
  `js\tweaks.js`, `API.md`, `scripts\external-test-instructions.txt`,
  `scripts\external-test-report-template.txt`,
  `scripts\publish-win-x64.cmd` e `backend\KOpt.Api.Tests\`.

## 2026-10-09 22:29 -03:00 — Estados iniciais explícitos e inventário de jogos

- **Evidência:** nas capturas, a avaliação de hardware ocorreu cerca de dois
  segundos após o backend iniciar, antes da primeira resposta de telemetria.
  A consulta direta confirmou CPU `warming_up` na primeira amostra e leitura
  disponível nas seguintes; GPU, frametime e temperaturas não têm provider
  real. O estado inicial do monitor pode chegar antes de o backend sincronizar
  a preferência persistida. O inventário já separava processos reais de jogos
  cadastrados manualmente, mas não tinha ação para cadastrar um processo
  observado como jogo.
- **Alterações:** métricas começam como “Consultando…” e tornam-se explicitamente
  indisponíveis se a API não conectar; falhas posteriores também não deixam
  traços residuais. Um descompasso transitório entre preferência e monitor
  agora aparece como “SINCRONIZANDO”; falha do backend marca o estado como
  indisponível. O inventário permite cadastrar processo observado na whitelist
  e/ou na lista de jogos, e os títulos/hints distinguem as duas listas.
  Corrigida a exibição em linha do hint HAGS. O pacote será criado com nome
  distinto para não sobrescrever cópias já extraídas.
- **Validação:** `dotnet build .\backend\KOpt.sln -c Release --no-restore
  --nologo` passou com 0 erros/warnings; a suíte passou com 133 testes da API,
  30 testes do host e 1 teste opt-in ignorado. `node --check` passou nos
  quatro scripts JavaScript alterados. O ZIP foi criado e verificado com os
  executáveis e assets esperados, e os hashes SHA-256 dos assets publicados
  coincidem com os fontes. SHA-256 do ZIP:
  `AD109C717F65D482342F0DA9CF1999D496D22ABE7545CA99E935E8ACA9F211B0`.
- **Limitações:** primeira amostra de CPU continua levando um intervalo de
  amostragem; demais sensores/frametime permanecem indisponíveis sem fonte.
- **Arquivos:** `js\diagnostics.js`, `js\preferences.js`, `js\game-mode.js`,
  `script.js`, `index.html`, `style.css`, `scripts\publish-win-x64.cmd` e
  `API.md`.

## 2026-10-09 22:03 -03:00 — Corrigindo aplicação do plano de energia

- **Diagnóstico:** o log local da execução registrou `PowerSetActiveScheme`
  retornando código 50 (`ERROR_NOT_SUPPORTED`) ao aplicar
  `high-performance-power-plan`. O diário dessa execução já continha o GUID
  `8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c`, e `powercfg /list` confirmou que este
  é o plano Alto desempenho ativo no computador. O build que gerou o ZIP
  testado usava o GUID Ultimate Performance, não listado neste sistema.
- **Alterações:** substituído o GUID pelo plano Alto desempenho padrão. Antes
  de ativar, o backend verifica se Game Mode ou o plano já estão habilitados;
  nesse caso informa que não houve alteração e não grava backup. Após falha
  real de ativação, tenta restaurar o snapshot, remove o diário se a reversão
  concluir e retorna `TWEAK_OPERATION_FAILED`; se a reversão falhar, preserva o
  backup com detalhes do estado da compensação. `GetStatus` e novas aplicações
  limpam registros antigos cujo estado atual já coincide com o backup original.
  O frontend identifica o caso sem alteração, e o erro da API agora informa a
  causa retornada em vez de apresentar somente uma mensagem genérica.
- **Validação:** suíte Release aprovada: 133 testes API passaram, 1 integração
  opt-in foi ignorada e 30 testes do host passaram. Teste somente leitura no
  computador atual confirmou que a detecção do plano corresponde ao GUID ativo.
  Publicado pacote self-contained em `dist\kopt-teste-externo-corrigido`;
  executáveis, instruções e arquivos da UI foram verificados. O aplicativo
  anterior não foi encerrado nem sobrescrito. Build Release final: 0 warnings
  e 0 erros. SHA-256 do ZIP:
  `0A5DD8A6347E369EEE623032F427F3C326379A8B10B50D82E0215ADF356152AF`.
- **Limitações:** o plano de energia pode não estar disponível em outros
  dispositivos; erros de sistema agora são explicados e tentativas falhas têm
  rollback verificável, mas não se força a instalação de esquemas ausentes.
- **Arquivos:** `backend\KOpt.Api\Services\WindowsTweakManager.cs`,
  `backend\KOpt.Api\Models\ApiException.cs`,
  `backend\KOpt.Api.Tests\WindowsTweakManagerTests.cs`, `js\tweaks.js`,
  `scripts\publish-win-x64.cmd`,
  `scripts\external-test-instructions.txt`,
  `scripts\external-test-report-template.txt`, `API.md` e
  `dist\kopt-teste-externo-corrigido`.

## 2026-10-09 18:35 -03:00 — Estado observacional do HAGS e painel Ring 0

- **Escopo:** corrigir a apresentação enganosa do painel Ring 0 conectado e
  facilitar a conferência da configuração HAGS após ajuste manual no Windows.
- **Alterações:** a leitura de `HwSchMode` usa explicitamente o hive de Registro
  de 64 bits e reconhece os valores DWORD conhecidos (1 desativado, 2 ativado);
  ausência continua indicada como padrão do Windows, não como estado efetivo.
  A UI expõe botão de atualização, mostra o HAGS como controle somente leitura
  e distingue configuração do Registro de ativação efetiva pelo driver. No modo
  backend, Ring 0 agora é rotulado como indisponível/sem driver e bloqueia
  explicitamente o toggle demonstrativo; processos da tabela são identificados
  como inventário Ring 3, sem alegação de métricas L3.
- O pacote win-x64 de teste externo foi regenerado em
  `dist\kopt-teste-externo.zip`; instruções e formulário também cobrem
  conferência manual do HAGS e indisponibilidade explícita de Ring 0.
- **Validação:** build passou sem warnings/erros; 127 testes API passaram e 1
  integração opt-in foi ignorada; 30 testes do host passaram. `node --check`
  passou em `js\tweaks.js` e `js\diagnostics.js`. A publicação self-contained
  win-x64 incluiu executáveis, PDBs, interface e documentos; os hashes dos
  arquivos fonte e empacotados conferem. SHA-256 do ZIP:
  `3AB1B107548EF2ADED69C609D19966860BFA7D05F090697234F37209208A7699`.
- **Limitações:** HAGS é observação de configuração, não validação em runtime
  do estado efetivo GPU/driver; pode depender de reinicialização. Ring 0 real
  não foi implementado: nenhum driver de kernel nem coleta PMU/DTS está
  instalado ou executado.
- **Arquivos:** `backend\KOpt.Api\Services\WindowsTweakManager.cs`,
  `backend\KOpt.Api.Tests\WindowsTweakManagerTests.cs`, `js\tweaks.js`,
  `js\diagnostics.js`, `index.html`, `API.md`,
  `scripts\external-test-instructions.txt`,
  `scripts\external-test-report-template.txt` e
  `dist\kopt-teste-externo.zip`.

## 2026-10-09 07:08 -03:00 — Pacote dedicado para teste externo

- **Escopo:** preparar uma pasta e um ZIP prontos para enviar a um testador em
  outro computador, com orientações de execução e retorno.
- **Alterações:** `scripts\publish-win-x64.cmd test` gera
  `dist\kopt-teste-externo` e `dist\kopt-teste-externo.zip`, usando publicação
  Release self-contained x64 com logs locais e PDBs. O pacote inclui
  `INSTRUCOES-TESTE.txt`, com pré-requisitos, cuidados e verificações sugeridas,
  e `MODELO-RELATORIO-TESTE.txt`, para registrar resultados sem solicitar dados
  pessoais desnecessários. `API.md` documenta o comando e os artefatos.
- **Validação:** build da solução aprovado com 0 warnings e 0 erros; 121 testes
  da API passaram, 1 teste opt-in foi ignorado e 30 testes do host passaram.
  Publicação self-contained concluída; executáveis e documentos essenciais
  presentes no ZIP. O SHA-256 de `web\index.html` no pacote correspondeu ao
  arquivo-fonte atual. SHA-256 do ZIP:
  `1D10BD26A348BF271D591D3291A790AD5259A3E1061B1A7FF1E68935349AAD42`.
- **Limitações:** pacote sem assinatura digital, destinado a testes privados
  autorizados; requer Windows x64 e Microsoft Edge WebView2 Evergreen Runtime.
  Não foi executado em um segundo computador. Logs podem conter nomes/PIDs de
  processos, caminhos e detalhes de exceções; devem ser revisados e enviados
  somente com consentimento, em privado.
- **Arquivos:** `scripts\publish-win-x64.cmd`,
  `scripts\external-test-instructions.txt`,
  `scripts\external-test-report-template.txt`, `API.md` e os artefatos em
  `dist\kopt-teste-externo`.

## 2026-10-09 07:02 -03:00 — Dados locais reais e limites demonstrativos

- **Escopo:** substituir a lista estática de processos por inventário Windows
  somente leitura e impedir que painéis conectados apresentem dados simulados
  como medições. Corrigir pontos de leitura HAGS/VRAM e facilitar a abertura da
  Proteção do Sistema.
- **Alterações:** `/system/processes` usa `WindowsProcessSnapshotProvider` e
  informa CPU amostrada por PID/horário de início, PID, memória e prioridade;
  processos ausentes deixam de acumular amostras. A interface consome a rota,
  atualiza o inventário e permite adicionar um executável observado à whitelist,
  que agora tem padrão vazio. A telemetria conectada usa o valor de CPU do
  backend e mostra como indisponíveis GPU, temperaturas, frametime, throttling e
  L3 quando não existe leitura real; benchmarks demonstrativos ficam bloqueados
  no modo conectado e Ring 0 não pode ser ativado nesse modo. O estado HAGS
  agora distingue configuração explícita de padrão do Windows, sem alegar qual
  estado efetivo o sistema escolheu quando o valor não está configurado. A
  leitura de VRAM prioriza o valor de Registro de 64 bits. O host desktop abre
  Proteção do Sistema por ação IPC fixa allowlisted; o navegador recebe
  instruções alternativas. Documentados contrato, limites e decisões.
- **Validação:** `dotnet build .\backend\KOpt.sln --no-restore --nologo`
  passou com 0 warnings e 0 erros; `dotnet test .\backend\KOpt.sln --no-build
  --nologo` passou com 121 testes API e 30 testes do host; um teste Windows
  opt-in foi ignorado. `node --check` passou nos nove scripts JavaScript.
- **Limitações:** GPU, temperaturas, frametime, L3 hit por processo e
  diagnóstico de gargalo real continuam sem fonte conectada; os cenários
  ilustrativos não são executados em modo conectado. Não foi integrado um
  catálogo comparativo externo de upgrades; recomendações permanecem vazias
  sem evidência e compatibilidade verificadas. HAGS permanece apenas
  observável, não alterável.
- **Arquivos:** `backend/KOpt.Api/Services/ProcessSnapshotProvider.cs`,
  `backend/KOpt.Api/Endpoints/ContractEndpoints.cs`,
  `backend/KOpt.Api/Services/HardwareReader.cs`,
  `backend/KOpt.Api/Services/WindowsTweakManager.cs`,
  `backend/KOpt.Api/Models/WindowsTweaks.cs`,
  `backend/KOpt.Api/Models/PreferencesDocument.cs`,
  `backend/KOpt.Api.Tests/ContractTests.cs`,
  `backend/KOpt.Api.Tests/TestApiFactory.cs`,
  `backend/KOpt.Api.Tests/PreferencesStoreTests.cs`,
  `backend/KOpt.Api.Tests/TweaksEndpointTests.cs`,
  `backend/KOpt.Api.Tests/GamesWhitelistEndpointTests.cs`,
  `desktop/KOpt.Desktop/MainWindow.xaml.cs`,
  `desktop/KOpt.Desktop/WebViewMessageValidator.cs`,
  `desktop/KOpt.Desktop.Tests/WebViewMessageValidatorTests.cs`,
  `js/app-data.js`, `js/app-state.js`, `js/game-mode.js`,
  `js/preferences.js`, `js/diagnostics.js`, `js/tweaks.js`,
  `script.js`, `index.html`, `API.md` e `.clinerules/estrutura.md`.

## 2026-10-09 06:35 -03:00 — Pacote de diagnóstico para retorno de testadores

- **Escopo:** disponibilizar uma compilação portátil Release que capture logs
  locais do host e saída padrão/erro do backend para investigação de falhas.
- **Alterações:** o host grava logs por sessão em
  `%LOCALAPPDATA%\KOpt\logs`, com limite por linha, preservação de uma linha por
  evento e aviso ao usuário se a escrita falhar. O script aceita o argumento
  `debug` para gerar `dist/kopt-win-x64-debug.zip` sem sobrescrever o pacote
  portátil regular. O pacote inclui PDBs para melhorar diagnóstico de exceções.
  O README orienta a reproduzir, fechar, revisar e enviar os logs em privado,
  alertando que podem conter nomes/PIDs de processos, caminhos do Windows e
  detalhes de exceções. Corrigido o script para arquivar a pasta correspondente
  à variante selecionada, garantindo a raiz `kopt-win-x64-debug` no ZIP.
- **Validação:** `dotnet build .\backend\KOpt.sln --no-restore --nologo`
  passou com 0 warnings/erros; `dotnet test .\backend\KOpt.sln --no-build
  --nologo` passou com 120 testes API aprovados, 1 teste Windows opt-in
  ignorado e 29 testes do host aprovados. `node --check` passou nos scripts
  JS alterados. O script de publicação terminou com sucesso; o ZIP contém 782
  entradas, os arquivos essenciais, a instrução de logs e `web/index.html` com
  SHA-256 igual ao arquivo-fonte (`474CE72022055E1EB225965DDAD686C4F33888E23B1E27119CC0A7040A3203E1`).
  SHA-256 do ZIP: `4520D7F15B25225518DFE48ACEDC761AC4D270DB388000AFA48C70D2D6E223C7`.
- **Limitações:** compilação Release com captura diagnóstica local; não é build
  Debug com depurador conectado nem assinatura digital. Requer Windows x64 e
  WebView2 Evergreen. Authenticode retorna `NotSigned`; compartilhar somente
  com testadores autorizados. Execução em outra máquina ainda não verificada.
- **Arquivos/artefatos:** `desktop/KOpt.Desktop/DiagnosticLog.cs`,
  `desktop/KOpt.Desktop/MainWindow.xaml.cs`,
  `desktop/KOpt.Desktop.Tests/DiagnosticLogTests.cs`,
  `scripts/publish-win-x64.cmd`, `API.md`,
  `.clinerules/estrutura.md` e `dist/kopt-win-x64-debug.zip`.

## 2026-10-09 02:55 -03:00 — Pacote portátil atualizado para testes externos

- **Escopo:** regenerar o artefato Windows x64 após as alterações recentes da
  interface e validar o conteúdo do ZIP.
- **Resultado:** gerado `dist/kopt-win-x64.zip` pelo script
  `scripts/publish-win-x64.cmd` (aprox. 112,5 MB). O arquivo
  `web/index.html` dentro do ZIP tem o mesmo SHA-256 do `index.html` atual.
  Foram conferidos os executáveis do host e backend, runtime .NET incluído,
  assets web, README e licença; o ZIP contém 782 entradas.
- **Limitações:** a assinatura Authenticode do host retorna `NotSigned`.
  Requer Windows x64 e Microsoft Edge WebView2 Evergreen; o teste em outro PC
  ainda precisa ser realizado. A licença proprietária restringe a cópia e
  distribuição sem autorização expressa do titular; compartilhar somente com
  testadores autorizados.
- **Arquivos/artefatos:** `dist/kopt-win-x64.zip` e
  `dist/kopt-win-x64/`; registro atualizado neste arquivo e em
  `.clinerules/estrutura.md`.

## 2026-10-09 02:48 -03:00 — Exibição do hardware detectado no computador do usuário

- **Escopo:** corrigir a aba Hardware & Diagnóstico para não mostrar
  especificações fixas como se fossem do computador em uso.
- **Alterações:**
  - Os cartões CPU, núcleos, cache L3, memória, GPU e VRAM agora são preenchidos
    com os dados de hardware retornados pelo backend local, usando a avaliação
    já integrada.
  - Sem API, com falha ou com campo indisponível, a interface exibe
    explicitamente “indisponível/não identificado”; não substitui os valores por
    dados de demonstração.
  - Gráficos e cenários demonstrativos continuam separados e identificados como
    demonstração.
  - Atualizados `API.md` e a orientação de integração.
- **Arquivos alterados:** `index.html`, `js/app-state.js`,
  `js/diagnostics.js`, `API.md`, `AI_CHANGELOG.md` e
  `.clinerules/estrutura.md`.
- **Validação:** `dotnet test .\backend\KOpt.sln --nologo` passou: 120 testes
  da API aprovados e 1 integração Windows opt-in ignorada; 28 testes do host
  aprovados; 0 falhas. `dotnet build .\backend\KOpt.sln --no-restore --nologo`
  passou com 0 warnings/erros. `node --check` passou em `js/app-state.js` e
  `js/diagnostics.js`. A interface foi conferida no navegador: sem API exibe os
  componentes como indisponíveis; ao receber um contrato de hardware de teste,
  preenche CPU, núcleos, L3, RAM, GPU e VRAM com esses valores.

## 2026-10-09 02:33 -03:00 — Etapa 11: avaliação inicial de upgrades baseada em evidências

- **Escopo:** iniciar a avaliação de upgrades com dados reais do backend,
  separando-a dos cenários demonstrativos e sem sugerir componentes sem
  evidências suficientes.
- **Alterações:**
  - Adicionado `GET /api/v1/diagnostics/upgrades`, somente leitura, que combina
    hardware identificado, telemetria disponível e estado de sessão do jogo.
    A leitura da sessão usa um snapshot passivo que não acorda o monitor nem
    inicia ações do Modo Jogo.
  - A resposta distingue evidências presentes e dados ausentes, informa o estado
    da avaliação e retorna recomendações vazias até haver medições e regras
    validadas.
  - A aba Hardware & Diagnóstico ganhou uma seção própria de avaliação, com
    hardware real recebido do backend, lacunas, botão de atualização e
    indisponibilidade explícita; gráficos e cartões fictícios continuam
    identificados como demonstração e não alimentam recomendações.
  - Atualizados o contrato do cliente, `API.md` e `.clinerules/estrutura.md`.
- **Arquivos alterados:** `backend/KOpt.Api/Models/Contracts.cs`,
  `backend/KOpt.Api/Endpoints/ContractEndpoints.cs`,
  `backend/KOpt.Api/Program.cs`,
  `backend/KOpt.Api/Services/GameSessionMonitor.cs`,
  `backend/KOpt.Api/Services/UpgradeAssessmentService.cs`,
  `backend/KOpt.Api.Tests/ContractTests.cs`,
  `backend/KOpt.Api.Tests/GameSessionEndpointTests.cs`,
  `backend/KOpt.Api.Tests/GameSessionMonitorTests.cs`,
  `backend/KOpt.Api.Tests/UpgradeAssessmentServiceTests.cs`,
  `js/api-client.js`, `js/app-state.js`, `js/diagnostics.js`, `script.js`,
  `index.html`, `style.css`, `API.md`, `.clinerules/estrutura.md` e
  `AI_CHANGELOG.md`.
- **Validação:** `dotnet test .\backend\KOpt.sln --nologo` passou com 120 testes
  da API e 28 do host, sem falhas; um teste Windows opt-in foi ignorado.
  `dotnet build .\backend\KOpt.sln --no-restore --nologo` passou com 0 warnings e
  0 erros; `node --check` passou nos quatro arquivos JavaScript alterados. A
  interface foi aberta no navegador com API desativada e mostrou claramente o
  estado indisponível, sem substituir dados por recomendações simuladas.
- **Limites:** etapa ainda não concluída. A telemetria atual não fornece uso
  real de GPU/VRAM nem frametime, não mede CPU por núcleo/processo e não registra
  capturas repetidas/contexto de compatibilidade. Nenhuma peça ou ganho de
  desempenho é recomendado neste build; ainda faltam fontes de dados, regras
  calibradas e validação de compatibilidade.

## 2026-10-08 04:10 -03:00 — Etapa 10: empacotamento de distribuição portátil

- **Escopo:** continuar a Etapa 10 produzindo um artefato de distribuição
  Windows x64 que possa ser compartilhado para testes locais sem declarar um
  instalador final.
- **Alterações:**
  - Atualizado `scripts/publish-win-x64.cmd` para gerar uma estrutura de saída em
    `dist\kopt-win-x64` e empacotar o resultado em `dist\kopt-win-x64.zip`.
  - O pacote inclui `README.txt`, `LICENSE.txt`, host, web assets e backend em
    subpasta separada, com validação dos arquivos essenciais antes do zip.
  - `API.md` documenta o artefato portátil como release testável e reforça que
    ele não substitui um instalador de produção assinado.
- **Arquivos alterados:** `scripts/publish-win-x64.cmd`, `API.md`,
  `AI_CHANGELOG.md`.
- **Validação:** o script foi revisado para manter a publicação self-contained e
  o empacotamento do artefato; a solução continua compatível com o projeto
  existente e usa o SDK fixado em `10.0.401`. O passo de empacotamento foi
  validado positivamente no workspace, mas o pacote ainda exige teste manual em
  máquina Windows para confirmar a execução prática em ambiente limpo.
- **Limites:** este artefato é um pacote portátil, não um instalador final,
  assinado, com atualização, remoção e licença de distribuição definidos.

## 2026-10-08 03:17 -03:00 — Etapa 10: migração .NET 10 e publicação self-contained

- **Escopo:** avançar a Etapa 10 escolhendo uma publicação Windows x64
  self-contained e remover a dependência do SDK/runtime .NET 11 RC.
- **Alterações:**
  - Instalado o SDK estável .NET 10 após autorização explícita do usuário.
  - Migrados os projetos de API, host e testes para `net10.0` /
    `net10.0-windows`; `Microsoft.AspNetCore.Mvc.Testing` fixado em `10.0.12`.
  - Movido o `global.json` para a raiz para fixar o SDK `10.0.401` e impedir
    seleção de SDK prerelease no workspace.
  - Criado perfil `win-x64` self-contained e script
    `scripts/publish-win-x64.cmd`, que publica host e backend separadamente e
    verifica arquivos essenciais sem alterar a política de execução do sistema.
  - Atualizados `API.md` e `.clinerules/estrutura.md` com o estado de runtime e
    os pré-requisitos/pendências de distribuição.
- **Arquivos alterados:** `global.json` (movido de `backend/global.json`),
  `backend/KOpt.Api/KOpt.Api.csproj`,
  `backend/KOpt.Api.Tests/KOpt.Api.Tests.csproj`,
  `desktop/KOpt.Desktop/KOpt.Desktop.csproj`,
  `desktop/KOpt.Desktop/Properties/PublishProfiles/win-x64.pubxml`,
  `desktop/KOpt.Desktop.Tests/KOpt.Desktop.Tests.csproj`, `API.md`,
  `.clinerules/estrutura.md`, `scripts/publish-win-x64.cmd` e
  `AI_CHANGELOG.md`.
- **Validação:** SDK `10.0.401`; solução completa passou com 116 testes da API
  e 28 do host, sem falhas e com 1 teste Windows opt-in ignorado. O script de
  publicação executou com sucesso e verificou host, assets web, executável e
  runtime do backend. `node --check` passou em todos os módulos JavaScript.
- **Limites:** pacote direcionado a Windows x64; não é instalador nem está
  assinado. O runtime Evergreen do WebView2 continua requisito externo. Não foi
  feito smoke test de inicialização do pacote publicado em máquina sem runtime
  .NET instalado.

Este arquivo melhora a rastreabilidade, mas não é um mecanismo inviolável:
qualquer pessoa ou ferramenta com permissão de escrita pode alterá-lo. Para
auditoria mais forte, mantenha o arquivo sob controle de versão, revise os diffs
e exija revisão humana antes de integrar mudanças.

## 2026-10-08 02:58 -03:00 — Correção segura dos tweaks

- **Escopo:** alinhar o contrato de `GET /api/v1/tweaks` com o estado do diário,
  fechar o endpoint legado de aplicação direta e validar o fluxo de tweaks sem
  mutações reais do Windows.
- **Alterações:**
  - `GET /api/v1/tweaks` continua usando o `IWindowsTweakManager`; os testes
    verificam o estado originado no diário e os campos consumidos pela interface.
  - `POST /api/v1/tweaks/apply` passou a responder `410 Gone`, sem aplicar
    alterações. O antigo `TweaksService`, que continha gravações diretas de
    Registro/plano de energia, foi removido junto aos contratos e registros DI
    exclusivos desse caminho.
  - A documentação da API descreve a fonte do estado e a rota legada desativada.
- **Arquivos alterados:**
  - `backend/KOpt.Api/Endpoints/ContractEndpoints.cs`
  - `backend/KOpt.Api/Program.cs`
  - `backend/KOpt.Api/Models/Contracts.cs`
  - `backend/KOpt.Api/Models/TweakCatalog.cs`
  - `backend/KOpt.Api.Tests/TweaksEndpointTests.cs`
  - `API.md`
  - Removido: `backend/KOpt.Api/Services/TweaksService.cs`
- **Validação:** testes focados: 12 passaram, 0 falharam; suíte completa:
  116 passaram, 0 falharam e 1 foi ignorado (teste de integração de processos
  opt-in). O SDK .NET 11 RC reportou `NETSDK1057`, aviso esperado de SDK preview.
- **Segurança/limites:** os testes de endpoint substituem o adapter de tweaks
  por um falso e isolam os arquivos de estado em diretório temporário. Nenhuma
  configuração real do Windows foi alterada ou restaurada nesta tarefa. O
  workspace não tem metadados Git disponíveis nesta sessão; portanto, esta
  entrada registra o trabalho e seus resultados, mas não comprova autoria
  exclusiva nem integridade criptográfica.
