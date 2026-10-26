Plano por etapas — correções do K-OPT

## Workspace Git e releases

A base oficial de trabalho do código-fonte é `D:\APPS\git`, branch principal
`main`. Não recriar o projeto em outra pasta nem usar cópias antigas como base.
Os releases e demais artefatos compilados ficam fora do versionamento em
`D:\APPS\git\releases`; essa pasta é ignorada pelo `.gitignore`. Os pacotes
históricos movidos do antigo `dist` estão em
`D:\APPS\git\releases\K-OPT`.

Estado de versões: o último pacote de teste local documentado é o portátil
`1.1.0-test` (ZIP extraído em 2026-10-17), não uma publicação pública. A última
publicação pública documentada é `0.1.1 alpha` no GitHub. Os MSI de versões
`1.0.8`, `1.0.9` e `1.1.0-test` são artefatos privados/de teste conforme
`RELEASES.md`; a publicação externa dos MSI `1.0.6` e `1.0.7` não está
confirmada nesta documentação. Não apresentar outros pacotes como publicados
publicamente sem confirmação.

## Objetivo e regras comuns

Resolver os problemas relatados nas abas Ponto de Restauração, Tweaks, Modo
Jogo e Hardware & Diagnóstico sem inventar dados nem declarar uma configuração
como efetiva quando só foi possível ler seu valor salvo.

Todas as etapas preservam a arquitetura atual (HTML/JS, host WPF/WebView2 e API
ASP.NET), mantêm operações do Windows em Ring 3, exigem leitura/rollback
verificáveis para mudanças e incluem testes/documentação relacionados à etapa.
Ring 0/PMU e suspensão/encerramento de processos continuam fora do escopo.

## Etapa 1 — Abertura e estados do Windows

- Rastrear e corrigir o fluxo do botão para abrir Proteção do Sistema; manter
  validação estrita de origem e mensagem IPC e apresentar falha com orientação
  útil.
- Verificar leitura/apresentação da configuração gravada de Modo de Jogo e
  HAGS. Distinguir configuração do Windows de uso efetivo por jogo/driver.
- Registrar `advanced-registry-tuning` como aguardando validação individual:
  o usuário forneceu um catálogo específico, mas nenhum valor será aplicado
  automaticamente antes da revisão de risco, escopo, permissões e reversão.
- Atualizar testes de host/API e documentação diretamente ligada a esses
  estados.

**Conclusão da etapa:** botão e fluxo de IPC verificados; estados exibem
configuração e limitações sem alegar eficácia; testes da área passam.

## Etapa 2 — Temporizador global de 1 ms

- Mover o switch para a aba Tweaks, mantendo a preferência global escolhida.
- Enquanto ligado, solicitar 1 ms continuamente; ao desligar, liberar a
  solicitação. Garantir liberação ao encerrar o backend, inclusive em erro e
  cancelamento.
- Tornar aquisição/liberação segura contra chamadas repetidas e mudanças
  concorrentes; adicionar testes com controlador substituível, sem alterar o
  temporizador real em testes.
- Atualizar a documentação do comportamento e dos impactos/limites.

**Conclusão da etapa:** o estado do switch controla uma solicitação global
durável somente enquanto habilitado, com liberação comprovada em desligamento e
encerramento; testes focados passam.

## Etapa 3 — Ajustes experimentais com reversão verificável

- Auditar os ajustes existentes de GPU de alto desempenho e otimizações de tela
  cheia por executável: disponibilidade, associação, estado observado, backup,
  confirmação, restauração e testes.
- Implementar o catálogo de Registro enviado pelo usuário como controles
  individuais — nunca como aplicação em lote:
  `Win32PrioritySeparation`; `NetworkThrottlingIndex`,
  `SystemResponsiveness` e tarefa MMCSS `Games`; `TcpAckFrequency`/`TCPNoDelay`
  por interface; `DisablePagingExecutive`; `PowerThrottlingOff`; tempos de
  desligamento e `AutoEndTasks`; configurações NTFS de último acesso e nomes
  8.3; `GameDVR_FSEBehaviorMode`/`GameDVR_DXGIHonorFSEWindowsCompatible`;
  `VisualFXSetting`; aceleração do mouse; `MouseDataQueueSize`; visibilidade de
  core parking; e `Delivery Optimization DownloadMode`.
- Para cada entrada, verificar documentação e comportamento atual do Windows,
  escopo (usuário/máquina/interface), elevação, necessidade de reinício,
  riscos colaterais, captura/restauração exata e evidência de desempenho.
  Cada controle deve ler o estado atual, mostrar o escopo e o impacto, exigir
  confirmação individual, persistir/verificar o backup antes da mutação e
  confirmar a restauração. Operações HKLM só podem usar helper fixo elevado
  sob demanda; não usar shell/comandos arbitrários nem elevar o backend.
- Ajustes TCP devem ser aplicados somente à interface explicitamente escolhida.
  `Win32PrioritySeparation` deve permitir escolher `0x26` ou `0x2A`;
  `SystemResponsiveness`, `0`, `10` ou `20` (padrão `20`); `HungAppTimeout`
  fica em `2000` ms. Não presumir ganhos; descrever efeitos colaterais, inclusive
  o risco de perder trabalho não salvo com `AutoEndTasks`.
- Nenhuma opção da lista pode ser descartada por omissão de alvos: o catálogo
  completo foi incluído pelo usuário abaixo. Se uma operação individual não
  puder oferecer estado e reversão seguros/verificáveis, ela deve aparecer com
  motivo explícito e sem permitir mutação até os pré-requisitos serem satisfeitos.
- Implementar `visual-effects-performance` somente se for possível definir uma
  configuração de perfil de usuário específica e restaurar/verificar
  exatamente o estado anterior, sem elevação. Caso contrário, manter bloqueado
  com explicação clara.
- Atualizar UI/descrições e documentação; não prometer ganhos e não ativar
  alterações sem backup persistido e confirmação.

**Conclusão da etapa:** cada ajuste exposto possui estado e reversão
verificáveis em testes; qualquer ajuste sem isso permanece indisponível e
explicado.

**Decisões confirmadas pelo usuário:** implementar o catálogo
completo fornecido abaixo em controles individuais, sem aplicar valores em
lote. `Win32PrioritySeparation`: opções `0x26` e `0x2A`;
`SystemResponsiveness`: opções `0`, `10` e `20`, com padrão `20`;
`HungAppTimeout`: `2000` ms. A conclusão continua condicionada a backup,
confirmação e restauração verificáveis em cada operação.

**Estado incremental (2026-10-16):** concluído somente o primeiro controle,
`Win32PrioritySeparation`. A interface consulta o valor atual, inicia em `0x26`
quando o valor não é uma das opções reconhecidas e envia a opção escolhida em
uma confirmação individual. A operação usa helper fixo com UAC, backup DWORD
persistido/verificado e restauração exata; a seleção exige reinicialização e
não promete melhoria de desempenho. Testes automatizados usam adapters falsos;
nenhuma alteração foi feita no Registro real. A Etapa 3 continua aberta: não
começar o ajuste seguinte até validar separadamente este resultado e receber
autorização para continuar.

**Verificação de documentação:** a documentação oficial do
[MMCSS no Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service)
afirma que valores de `SystemResponsiveness` abaixo de 10 são tratados como 20;
portanto, a opção `0` pode ser mantida para transparência/compatibilidade com a
escolha do usuário, mas não será descrita como reserva zero nem como liberação
adicional de CPU. A mesma documentação informa que `GPU Priority` ainda não é
usado pelo MMCSS; esse valor não será apresentado como uma priorização gráfica
efetiva. Os demais efeitos alegados no catálogo permanecem não comprovados e não
serão prometidos pela interface.

**Atualização autorizada pelo usuário — família de valores globais HKLM
(2026-10-16):** além de `Win32PrioritySeparation`, foram ligados como controles
individuais `NetworkThrottlingIndex`, `SystemResponsiveness`, os dois valores da
tarefa MMCSS `Games`, `DisablePagingExecutive`, `PowerThrottlingOff`, os dois
valores NTFS, `MouseDataQueueSize`, a visibilidade da opção de Core Parking e
`Delivery Optimization DownloadMode`. Cada operação usa somente alvo/valor
fixos, exige UAC, persiste e verifica snapshot DWORD antes da escrita e restaura
o valor ou a ausência original. A UI exige uma confirmação e operação por vez.
Não houve escrita no Registro real nem teste manual de UAC. Testes validados:
API 221 aprovados e 1 teste Windows opt-in ignorado; host 78 aprovados; teste
focado JavaScript 9 aprovados.

**Fechamento da Etapa 3:** os controles aprovados para operação têm leitura de
estado, confirmação individual, backup verificado e caminho de restauração
testado. Os itens restantes foram incluídos como IDs conhecidos, mas permanecem
bloqueados com justificativa específica em `GET /tweaks`: TCP alteraria toda a
interface sem ganho comprovado; tempos de encerramento/`AutoEndTasks` podem
interromper gravações ou perder dados; as opções globais GameDVR têm escopo
mais amplo que o controle já disponível por executável; e aceleração do mouse
altera a preferência global do usuário sem efeito garantido em jogos. Nenhum
desses itens executa mutação, nem o identificador agregador aplica valores em
lote. A auditoria das limitações e das traduções foi validada; a Etapa 3 está
concluída dentro desse escopo seguro. A Etapa 4 foi solicitada pelo usuário e
está em andamento.

## Etapa 4 — Hardware e diagnóstico com dados reais

- Corrigir a capacidade VRAM associada ao adaptador correto, evitando
  truncamento/ambiguidade de WMI e sem presumir a capacidade da RTX 3070.
- Investigar e integrar provedores somente leitura para NVIDIA NVAPI, AMD ADLX
  e Intel IGCL; carregar cada provedor apenas quando houver GPU/driver compatível
  e não distribuir binários proprietários sem validar suas licenças.
- Tornar uso, memória, temperatura e throttling disponíveis apenas quando a API
  do fabricante fornecer uma leitura real, identificando origem e motivo de
  indisponibilidade; preservar Ring 3 e não pedir elevação.
- Verificar e tornar claros os requisitos e causas de indisponibilidade de
  RTSS/ETW, sessão manual e permissões para frametime.
- Ajustar UI para distinguir cenários/gráficos demonstrativos de telemetria
  real; a análise real só usa amostras atuais, compatíveis e suficientes.
- Frametime continuará condicionado a sessão manual e fonte RTSS/ETW; L3 Hit
  só será exibido quando existir contador compatível e evidência real.
- Manter null/indisponível quando não houver fonte confiável; não fabricar uso
  de GPU, VRAM utilizada, temperatura, frametime ou gargalo.
- Adicionar testes dos provedores, leituras disponíveis/indisponíveis,
  backend desconectado e estados de captura; atualizar traduções e `API.md`.

**Conclusão da etapa:** valores apresentados como reais provêm de fonte
verificada; dados ausentes e requisitos aparecem explicitamente; testes focados
passam.

**Estado em 2026-10-18:** o uso de GPU e a VRAM dedicada usam contadores PDH do
Windows. Em máquinas NVIDIA, temperatura do núcleo e indicação de proteção
térmica podem ser consultadas em modo somente leitura pelo NVAPI presente no
diretório do sistema; nenhum binário NVAPI é empacotado. ADLX e IGCL ainda não
estão integrados. Temperatura de CPU e L3 Hit permanecem indisponíveis sem uma
fonte compatível. A etapa segue em andamento para validação em diferentes
drivers/adaptadores e conclusão dos demais provedores.

## Etapa 5 — Traduções e regressão integrada

- Auditar e completar descrições alteradas nos 15 idiomas oferecidos pela
  interface, preservando o mecanismo de localização.
- Atualizar `API.md` e documentação relacionada para refletir o comportamento
  final de todas as etapas.
- Rodar testes .NET/API/host, verificações JavaScript e outros validadores
  focados pertinentes; corrigir regressões causadas pelas mudanças.

**Conclusão da etapa:** textos das áreas alteradas estão preenchidos nos
idiomas suportados, documentação coincide com o código e validações relevantes
passam.

**Validação Copilot — fluxo da aba Tweaks (2026-10-17):** o botão permite
submeter uma ou várias alterações pendentes quando a API está habilitada; cada
operação continua sendo uma requisição individual sequencial, com tentativa das
seguintes após falha parcial. Desativar um ajuste ativo é descrito como
restauração do backup original. O catálogo experimental usa duas colunas em
telas largas e uma em telas estreitas. Corrigido também o escopo de
`translateUiText`, que causava `ReferenceError` ao atualizar o botão; o teste
agora carrega essa função no escopo global do harness. Validação: 26 testes
JavaScript passaram, assim como `node --check` dos módulos; no navegador local
sem API, a aba renderizou sem erro e a grade calculou duas colunas. A execução
de mutações reais e a validação visual com backend conectado não foram feitas.
Foi gerado `releases\K-OPT\test\KOpt-Test-Setup-x64.msi` como ProductVersion 1.1.0,
incluindo as fontes atuais; build WiX sem warnings/erros e metadados confirmados.
SHA-256: `7C7D7A49BEB2F9F4D6E585D5A0B30AD56FF888D2880231B3CCE5CFE483EA070F`.
O MSI não está assinado nem instalado em conta externa.

**Organização dos pacotes de teste locais (2026-10-17):** os dois portáteis
foram identificados em `releases\K-OPT\test` usando a versão-base e o número
de build. `1.1.0 - build 00 - MSI isolado` é o payload portátil extraído do MSI.
`1.1.0 - build 01 - Tweaks e layout responsivo` é o pacote posterior, com
incrementos no fluxo e na apresentação da aba Tweaks. O build 01 é o pacote
mais recente para teste funcional passivo; isso não o torna uma publicação
pública nem muda o MSI de origem do build 00.

**Ajuste visual após feedback do Claude (2026-10-17):** os avisos da aba
Tweaks agora ficam num container com `gap` controlado, sem margens verticais
independentes; há 18 px entre o grupo de avisos e os cartões. Para aproveitar
a coluna vazia, o cartão de ajustes avançados atravessa as duas colunas e sua
lista é distribuída em duas colunas internas no desktop, voltando a uma coluna
em telas estreitas. Regressão coberta por teste. Validação: 28 testes JS e
checagens de sintaxe passaram; navegador local confirmou duas colunas em
1440 px e layout sem overflow horizontal/colunas únicas em 390 px. Backend
desconectado; mudanças reais do Windows não testadas.

## Protocolo de avanço

As etapas serão executadas em ordem e separadamente. Ao concluir uma etapa,
apresentarei o que mudou, testes/resultados e limitações restantes, e pararei
aguardando o comando explícito do usuário: **“continuar para a Etapa N”**. Não
iniciarei a etapa seguinte sem esse comando.

## Notas conhecidas para investigação

- Já existe caminho IPC de Proteção do Sistema, leitura de estados do Modo de
  Jogo/HAGS, tweaks de GPU/tela cheia por executável e fontes de frametime RTSS/
  ETW. Investigar a falha observada antes de duplicar mecanismos.
- Captura ETW depende das permissões disponíveis no Windows; frametime está
  vinculado a uma sessão manual.
- O usuário enviou uma lista explícita de candidatos para
  `advanced-registry-tuning`; isso autoriza avaliá-los individualmente, não
  presumir que todo valor deve ser aplicado nem que as alegações de ganho sejam
  comprovadas.
- A solicitação anterior autoriza revisar os três ajustes experimentais
  indicados, sempre com confirmação e restauração verificável.



  o advanced-registry-tuning é um conjunto de alteraçoes no registro do windows, nao especifiquei a voce quais alteraçoes logo voce desconsidera automaticamente, vou enviar o conjunto de alteraçoes de advanced registry tuning

1. Escalonamento da CPU e Duração do Quantum (Win32PrioritySeparation)
O Windows gerencia fatias de tempo da CPU chamadas quanta[5]. Essa chave de 6 bits (formato AABBCC) determina se o processador deve favorecer a aplicação em primeiro plano (foreground / jogo) e qual a duração dessas fatias[5].

Caminho: HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\PriorityControl[6]

Nome do Valor: Win32PrioritySeparation (tipo REG_DWORD)[6]

Valores Recomendados:

0x26 (Hexadecimal) / 38 (Decimal): Perfil Short, Variable, High foreground boost (3:1)[11]. Garante que a aplicação ativa receba fatias curtas com até o triplo de tempo de CPU em relação aos processos secundários, sendo a configuração otimizada padrão para clientes interativos e jogos[11].

0x2A (Hexadecimal) / 42 (Decimal): Perfil Short, Fixed, High foreground separation[13]. Utiliza fatias curtas e fixas, eliminando a variação dinâmica de tempo[13]. Muito utilizado em cenários de e-Sports para reduzir o jitter de frametime e conferir maior consistência à resposta de entrada do mouse, embora retire a expansão dinâmica do quantum sob picos de carga[13].

Ganho Real: Redução de atrasos na alternância de contexto (context switching) e priorização temporal da thread ativa do jogo[19].

2. Remoção de Limitação de Rede e MMCSS (SystemProfile)
O serviço Multimedia Class Scheduler Service (MMCSS) foi projetado para priorizar áudio e vídeo contínuos, mas impõe travas artificiais na pilha de rede e reserva CPU para serviços de segundo plano[22].

Caminho: HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile[23]

Ajustes de Throughput e CPU:

NetworkThrottlingIndex = ffffffff (Hexadecimal): Por padrão (valor decimal 10), o MMCSS limita o tráfego de rede não multimídia a 10 pacotes por milissegundo (~10.000 pacotes/s ou cerca de 15 MB/s)[23]. O valor 0xFFFFFFFF desativa completamente essa limitação artificial na camada NDIS, permitindo que a placa de rede atinja a taxa máxima de transferência em conexões Gigabit[23].

SystemResponsiveness = 10 ou 0 (Decimal): Por padrão (20), o Windows reserva 20% dos recursos de processamento da CPU para serviços de fundo durante atividades multimídia[23]. Reduzir para 10 ou 0 libera essa margem de processamento exclusivamente para a aplicação em primeiro plano[23].

Priorização de Jogos no MMCSS:

Caminho: ...\SystemProfile\Tasks\Games[35]

GPU Priority = 8 (Decimal) e Priority = 6 (Decimal): Concede prioridade máxima de agendamento de CPU e processamento gráfico dentro das políticas multimídia do sistema[35].

3. Redução de Latência TCP/IP (Desativação do Algoritmo de Nagle)
Por padrão, o Windows aguarda até 200 ms para acumular pequenos pacotes em um único segmento maior antes do envio (Algoritmo de Nagle) e retém o envio de confirmações (Delayed ACK)[37][39].

Caminho: HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{GUID-da-sua-placa-de-rede}[37]

Valores a Criar/Modificar:

TcpAckFrequency = 1 (DWORD): Força o envio imediato de um pacote de confirmação (ACK) para cada segmento TCP recebido, eliminando a janela de atraso[37].

TCPNoDelay = 1 (DWORD): Desativa o buffering do Algoritmo de Nagle, transmitindo os dados pelo socket instantaneamente[37].

Ganho Real: Redução direta de latência e ping em jogos online que trafegam dados via TCP[37]. (Nota de engenharia: aumenta a taxa de interrupções de hardware DPC/ISR na placa de rede, o que em PCs modernos é absorvido com tranquilidade via RSS)[44][45].

4. Retenção do Kernel na Memória RAM Física (DisablePagingExecutive)
O subsistema de memória do Windows pode paginar partes do kernel e drivers inativos para o arquivo de paginação em disco (pagefile.sys)[46][47].

Caminho: HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management[46]
Nome do Valor: DisablePagingExecutive (tipo REG_DWORD)[46]
Valor Otimizado: 1 (o padrão nativo é 0)[46][47]
Ganho Real: Força o executivo do kernel e os drivers a permanecerem travados na memória RAM física[46]. Em sistemas com 16 GB de RAM ou mais, elimina hard page faults e micro-travamentos causados pela espera de leitura do kernel a partir do disco[41][46].
5. Desativação do Estrangulamento de Energia (PowerThrottlingOff)
O Windows possui mecanismos de economia de energia que reduzem a frequência de clock e aplicam restrições operacionais a processos de fundo[50][51].

Caminho: HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling[50]
Nome do Valor: PowerThrottlingOff (tipo REG_DWORD)[51][52]
Valor Otimizado: 1[51][52]
Ganho Real: Impede que o sistema operacional rebaixe a prioridade energética de threads secundárias do motor do jogo (como descompressão de áudio ou simulação de física) que estejam operando fora da janela principal[50][51].
6. Aceleração do Encerramento do Sistema (Shutdown Responsiveness)
Reduz o tempo de espera concedido a serviços e aplicativos antes que o Windows os encerre no desligamento[53].

WaitToKillServiceTimeout (HKLM\SYSTEM\CurrentControlSet\Control): Reduzido de 5000 ms para 2000 ms[53][54].
WaitToKillAppTimeout (HKCU\Control Panel\Desktop): Reduzido de 20000 ms para 2000 ms[53][54].
HungAppTimeout (HKCU\Control Panel\Desktop): Reduzido de 5000 ms para 1000 a 2000 ms[53][54].
AutoEndTasks (HKCU\Control Panel\Desktop): Alterado para 1 (encerra processos travados sem travar a tela)[53][54].
Aviso de Engenharia: Nunca reduza esses tempos abaixo de 2000 ms, pois serviços de banco de dados e arquivos de log precisam desse intervalo para descarregar buffers e evitar corrupção de dados (dirty shutdown)[55].
segunda lista

1. Otimizações de I/O no Sistema de Arquivos (NTFS)
Quando um jogo moderno lê texturas ou modelos do SSD/NVMe, o sistema de arquivos NTFS executa verificações de metadados legadas que geram escritas desnecessárias [cite: 381, 416]:

Desativação da Atualização de Último Acesso ( NTFSDisableLastAccessUpdate ):

Caminho: HKLM\SYSTEM\CurrentControlSet\Control\FileSystem [cite: 382]

Valor: 1 (DWORD) [cite: 382]

Mecanismo: Por padrão, toda vez que um arquivo ou pasta é lido (leitura de assets de um jogo), o NTFS grava a data/hora exata do acesso de volta no disco [cite: 381]. Mudar para 1 elimina essas operações extras de escrita, reduzindo a sobrecarga de I/O em discos rápidos e SSDs [cite: 381, 416].

Desativação de Nomes Curtos 8.3 ( NtfsDisable8dot3NameCreation ):

Caminho: HKLM\SYSTEM\CurrentControlSet\Control\FileSystem

Valor: 1 (DWORD)

Mecanismo: Para manter compatibilidade com sistemas legados (MS-DOS de 16 bits), o Windows gera um nome curto secundário para cada arquivo longo criado [cite: 382]. Desativar isso acelera a indexação e a busca em pastas com milhares de arquivos [cite: 382, 416].

2. Otimizações Gráficas de Modo Usuário (DWM e DirectX em HKCU)
Esses ajustes operam em HKEY_CURRENT_USER, o que significa que não exigem privilégios de Administrador (Ring 3 puro) [cite: 1, 14, 67]:

Desativação Global de Otimizações de Tela Inteira ( GameDVR_FSEBehaviorMode ):

Caminho: HKCU\System\GameConfigStore [cite: 67, 113, 200]

Valores: GameDVR_FSEBehaviorMode = 2 e GameDVR_DXGIHonorFSEWindowsCompatible = 1 [cite: 67, 113, 200]

Mecanismo: Por padrão, o Windows 10/11 roda jogos em um modo híbrido (Fullscreen Optimizations), permitindo que a interface do DWM desenhe sobreposições sobre o jogo [cite: 66]. Forçar o modo 2 garante que o jogo obtenha controle exclusivo do hardware de renderização ( True Exclusive Fullscreen ), reduzindo a latência de apresentação e eliminando engasgos (stuttering) [cite: 66, 67].

Ajuste para Melhor Desempenho Visual ( VisualFXSetting ):

Caminho: HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects [cite: 414]

Valor: 2 (DWORD) [cite: 414]

Mecanismo: Desativa animações supérfluas de janelas, efeitos de esmaecimento e sombras do Desktop Window Manager (DWM), liberando memória e ciclos da GPU [cite: 414].

3. Fila de Interrupções e Resposta de Entrada (Mouse & Teclado)
Para jogos competitivos onde a precisão de mira é vital, há dois ajustes documentados de baixa latência [cite: 58, 64]:

Remoção de Aceleração Artificial do Mouse (Curva Linear 1:1):

Caminho: HKCU\Control Panel\Mouse [cite: 64, 130]

Valores: MouseSpeed = "0", MouseThreshold1 = "0", MouseThreshold2 = "0" [cite: 64, 130, 170]

Mecanismo: Remove o ganho não-linear que o Windows aplica ao cursor conforme a velocidade do movimento, garantindo que a entrada do sensor físico corresponda rigorosamente à distância percorrida no monitor [cite: 64].

Expansão da Fila de Pacotes do Mouse ( MouseDataQueueSize ):

Caminho: HKLM\SYSTEM\CurrentControlSet\Services\mouclass\Parameters [cite: 170]

Valor: 0x000000C8 (200 em decimal, padrão nativo é 100)

Mecanismo: Em mouses modernos com alta taxa de amostragem (polling rate de 1000 Hz a 8000 Hz), o buffer padrão do Windows pode estourar durante picos momentâneos de carga da CPU, causando descarte de cliques ou movimentos travados (dropped inputs). Dobrar esse buffer previne a perda de pacotes de entrada [cite: 42, 170].

4. Eliminação de Latência de Retomada de Núcleos (CPU Core Parking)
Caminho: HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerSettings\54533251-82be-4824-96c1-47b60b740d00\0cc5b647-c196-478f-a5e3-647960ef56db
Valor: Attributes = 0 (torna visível a opção oculta de núcleos estacionados)
Mecanismo: Por padrão, para economizar energia, o Windows "estaciona" (desliga temporariamente) núcleos secundários da CPU [cite: 59, 68]. Quando o jogo de repente precisa despachar uma thread pesada de física para um núcleo desligado, ocorre uma penalidade de latência de dezenas de microssegundos até o silício retomar a frequência ativa [cite: 59, 245]. No perfil de alto desempenho, manter 100% dos núcleos desestacionados elimina essa oscilação de frametime [cite: 59, 245].
5. Bloqueio de Upload P2P em Segundo Plano (Delivery Optimization)
Caminho: HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings [cite: 154, 217]
Valor: DownloadMode = 0 (DWORD) [cite: 154, 217]
Mecanismo: O recurso Otimização de Entrega do Windows transforma o seu PC em um nó de torrent/P2P para enviar partes de atualizações do Windows para outros computadores na internet [cite: 154, 217]. Definir como 0 desativa os uploads em segundo plano, impedindo que o Windows congestione a sua banda de rede e gere oscilações de ping durante as partidas [cite: 154, 217].