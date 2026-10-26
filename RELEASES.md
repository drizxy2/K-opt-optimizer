# K-OPT — versões e artefatos

O código-fonte e o repositório Git ficam em `D:\APPS\git`. Novos pacotes devem
ser gerados em `D:\APPS\git\releases`, pasta ignorada pelo Git. Os artefatos
históricos transferidos do antigo `dist` foram preservados em
`D:\APPS\git\releases\K-OPT`; os caminhos antigos nesta seção foram atualizados
para indicar essa localização arquivada.

## Estado mais recente

- **Última publicação pública documentada:** `0.1.1 alpha`, pacote portátil
  publicado no GitHub. O README desse pacote não declara a versão; a
  classificação foi informada pelo desenvolvedor e os metadados internos
  indicam `1.0.0.0`.
- **Pacote de teste mais recente:** `1.1.0 - build 01 - Tweaks e layout responsivo`,
  em `D:\APPS\git\releases\K-OPT\test`. É a compilação posterior com os
  incrementos do fluxo e do layout da aba Tweaks.
- **Build-base portátil:** `1.1.0 - build 00 - MSI isolado`, extraído do MSI
  de teste da versão 1.1.0.
- Os pacotes não estão assinados nem foram instalados em conta externa.
- **MSI de teste mais recente:** `1.1.0-test`, em
  `D:\APPS\git\releases\K-OPT\test\KOpt-Test-Setup-x64.msi`, também privado e
  não publicado publicamente.

## Releases identificados

| Versão | Categoria | Local | Identificação |
| --- | --- | --- | --- |
| `0.1.1 alpha` | Pacote portátil publicado no GitHub | `releases\K-OPT\releases\0.1.1-alpha\github-portable` | Classificação informada pelo desenvolvedor. O README do pacote confirma que é uma distribuição portátil do GitHub, mas não declara essa versão; metadados internos dos executáveis indicam `1.0.0.0`. |
| `1.0.6` | Instalador MSI | `releases\K-OPT\releases\1.0.6` | Guia de instalação e projeto WiX identificam `1.0.6`. O MSI é acompanhado por instruções, licença e `SHA256SUMS.txt`; publicação externa não confirmada. |
| `1.0.7` | Instalador MSI independente | `releases\K-OPT\releases\1.0.7` | Instala como linha `K-OPT 1.x`, lado a lado sem remover a 1.0.6; verifique o checksum e leia `INSTRUCOES-INSTALACAO.txt`. Publicação externa não confirmada. |
| `1.0.8` | MSI privado para teste | `releases\K-OPT\releases\1.0.8` | Gerado em 2026-10-15 para validação em conta de teste; contém as alterações atuais do workspace, não está assinado e ainda não foi instalado em conta externa. |
| `1.0.9` | MSI privado para teste | `releases\K-OPT\releases\1.0.9` | Inclui a apresentação simplificada de GPUs; contém as fontes atuais do workspace, não está assinado e ainda não foi instalado em conta externa. |
| `1.1.0-test` | MSI isolado de teste | `releases\K-OPT\test\KOpt-Test-Setup-x64.msi` | Gerado com as alterações atuais do workspace e ProductVersion 1.1.0; identidade/pasta exclusivas, sem atualizar a linha normal 1.x. Não assinado nem instalado em conta externa. |
| `1.1.0 - build 00` | Pasta e ZIP portáteis para teste | `releases\K-OPT\test\1.1.0 - build 00 - MSI isolado` e ZIP correspondente | Extraído do payload do MSI isolado em 2026-10-17, sem recompilar nem substituir o instalador. |
| `1.1.0 - build 01` | Pasta e ZIP portáteis de teste externo | `releases\K-OPT\test\1.1.0 - build 01 - Tweaks e layout responsivo` e ZIP correspondente | Build posterior; incrementos: fluxo de aplicação dos tweaks e layout responsivo da aba Tweaks. Roteiro de teste passivo; não executar mutações reais do Windows. |

O SHA-256 do MSI `1.0.6` mantido é
`D068A81FBDE7FB53E273D4DC08206ADC2B983E38CE0B365F9F1B85E5DFBABC57`.
Antes da reorganização, quatro cópias do MSI tinham esse mesmo hash. Foi
mantida uma cópia de distribuição junto aos materiais da versão; as cópias
em `installer\bin` e `installer\obj` permanecem como saídas geradas do build,
não como cópias adicionais de distribuição.

O SHA-256 do MSI `1.0.7` independente é
`F69A44D70AC64A0ADDB92451C37AD6DA4322AABCB1F34A86479D6942453D78F0`.
Ele declara `ProductVersion` `1.0.7` e instala na pasta própria `K-OPT 1.x`,
sem atualizar ou remover o MSI 1.0.6 e sem precisar da mídia dele. Se aparecer
uma solicitação de origem antiga `github fix` ao abrir este MSI, cancele a
operação antiga e inicie este arquivo diretamente. A instalação real ainda
requer smoke test manual em uma máquina externa.

O MSI `1.0.8` foi gerado para teste privado com as fontes atuais da raiz e
declara `ProductVersion` `1.0.8`, com o mesmo `UpgradeCode` da linha 1.x. O
SHA-256 é
`2190D3D1AC5A7F834778DC631E601FF7EECDE08ECC016B1FED9734469BEB4DAF`.
O pacote não tem assinatura Authenticode. Ainda é necessário instalá-lo e
executá-lo na conta/máquina de teste; a verificação feita aqui confirmou
metadados MSI e presença dos executáveis e assets esperados, não o
comportamento do instalador em uma conta Windows limpa.

O MSI `1.0.9` contém a apresentação atualizada dos adaptadores gráficos e
declara `ProductVersion` `1.0.9`, mantendo o `UpgradeCode` da linha 1.x. O
SHA-256 é
`4D47DFBFE3CEB09C9328F09E647793ED1C5F5C90CDE1F1CA8B50153BC911180B`.
O build WiX passou e os executáveis/assets esperados foram verificados dentro
do MSI. Continua sem assinatura Authenticode e precisa ser instalado e testado
na conta de teste.

Após um relato de que o MSI 1.0.9 pedia a mídia antiga 1.0.8, foi criado um
instalador isolado em `releases\K-OPT\test\KOpt-Test-Setup-x64.msi`. A versão atual
declara `ProductName` `K-OPT Test` e `ProductVersion` `1.1.0`, usa identidade
de atualização exclusiva e instala em pasta própria, sem atualizar a linha
normal K-OPT 1.x. O build WiX passou sem warnings ou erros; os metadados do MSI
foram lidos diretamente da tabela `Property`. O pacote permanece sem assinatura
e ainda não foi instalado em conta externa. Pode coexistir com a versão
oficial; instale como teste por usuário e desinstale K-OPT Test em Aplicativos
Instalados ao terminar. SHA-256:
`7C7D7A49BEB2F9F4D6E585D5A0B30AD56FF888D2880231B3CCE5CFE483EA070F`.

Em 2026-10-17, o payload desse MSI foi extraído para a distribuição
portátil `1.1.0 - build 00 - MSI isolado`, sem recompilar o aplicativo e sem
remover ou substituir o MSI. A pasta e o ZIP contêm 993 arquivos. A comparação
de caminhos, tamanhos e SHA-256 do payload passou; o ZIP tem SHA-256
`A4AD8CD49C1ACAC56A7F8C7B52CAEB4E83DA88075089CF010CA23529DFA2B017`.
O MSI de origem tem SHA-256
`7C7D7A49BEB2F9F4D6E585D5A0B30AD56FF888D2880231B3CCE5CFE483EA070F`.
Como nas demais distribuições portáteis, os dados do usuário continuam no
perfil Windows (`LOCALAPPDATA`) e são compartilhados com outras versões
executadas na mesma conta. O pacote requer Windows x64 e WebView2 Evergreen e
não tem assinatura Authenticode.

O pacote `1.1.0 - build 01 - Tweaks e layout responsivo` é uma compilação
Release portátil, sem ofuscação, com instruções para teste funcional passivo.
Os incrementos incluem o fluxo de submissão dos tweaks e refinamentos visuais
responsivos da aba Tweaks. O roteiro pede para não aplicar tweaks nem alterações
do Windows. Os 996 arquivos foram verificados contra a pasta por caminho,
tamanho e SHA-256. O ZIP tem SHA-256
`5F75B2614A27C8C472E36A3A337A9ED52E12F875647AFF29826627A4722B397D`.

## Arquivos históricos e locais

- `releases\K-OPT\archive\version-unconfirmed`: seis ZIPs portáteis/de teste anteriores,
  cujas versões não foram confirmadas. ZIPs são mantidos como artefatos
  históricos; cópias expandidas idênticas foram removidas após verificação
  arquivo a arquivo.
- `releases\K-OPT\archive\superseded-msi\1.0.7-pre-isolation`: build anterior do MSI
  1.0.7, mantido para referência. Não é o pacote recomendado para distribuição;
  seu `UpgradeCode` era compartilhado com o MSI 1.0.6.
- `releases\K-OPT\archive\legacy-docs-v1.0.0`: guia antigo que identifica um pacote MSI
  `1.0.0`, sem o respectivo MSI.
- `releases\K-OPT\archive\local-runtime-data`: perfis locais do WebView2 que estavam
  misturados com cópias expandidas dos pacotes. Podem conter dados de navegação
  ou estado local; não incluir em releases nem compartilhar sem revisão.

## Geração do MSI

`.\scripts\publish-win-x64.cmd msi` gera o MSI dentro de
`releases\<ProductVersion>\`. A versão padrão atual é `1.0.7`; uma versão
definida por `KOPT_PRODUCT_VERSION` usa uma subpasta com o mesmo valor.
Esse valor padrão é legado e não representa o pacote de teste mais recente nem
uma decisão da próxima versão pública; defina `KOPT_PRODUCT_VERSION`
explicitamente e confirme a versão antes de gerar/publicar um MSI.
`.\scripts\publish-win-x64.cmd test` gera a pasta e o ZIP de teste externo
dentro de `releases\K-OPT\test`, sem versão semântica. O pacote MSI de teste
isolado é gerado separadamente por `.\scripts\publish-win-x64.cmd msi-test`.
`installer\KOpt.Installer` permanece no local de projeto/build.
