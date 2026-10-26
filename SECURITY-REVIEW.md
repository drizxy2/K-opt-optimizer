# Revisão de privacidade dos logs

**Data:** 2026-10-17  
**Escopo:** logs de diagnóstico recentes do K-OPT e código que os grava ou
encaminha. Esta revisão não é uma auditoria geral do aplicativo.

## Resumo

Os dois logs mais recentes examinados continham somente eventos de inicialização
e encerramento do host/backend. Não foi encontrado neles token, senha,
cabeçalho de autorização nem corpo de requisição. Eles continham versão do
aplicativo, horários, porta loopback e caminhos locais completos para os dados
de preferências e para a instalação do backend; esses caminhos revelam o nome
do perfil do Windows e a estrutura local de diretórios.

A implementação também encaminha stdout/stderr do backend para o log sem
mascaramento geral. Dependendo dos eventos ocorridos, outras sessões podem
registrar nomes de executáveis, PIDs, caminhos e detalhes de exceções. A
verificação não encontrou evidência de envio automático desses arquivos para
fora do computador. O risco confirmado é de exposição local ou ao compartilhar
um log sem revisão.

## Achados

| # | Gravidade | Achado | Evidência |
|---|---|---|---|
| 1 | Baixa | Os caminhos completos registrados nos logs podem identificar o perfil de usuário do Windows e revelar a localização da instalação e dos arquivos de preferências. | Nas duas sessões de 2026-10-17 examinadas, os eventos de inicialização registraram o caminho das preferências e o caminho raiz do backend. |
| 2 | Baixa | O log não aplica redação geral ao conteúdo encaminhado do backend; se esses eventos ocorrerem, nomes de executáveis, PIDs, caminhos e exceções podem ser incluídos. | [DiagnosticLog.cs](./desktop/KOpt.Desktop/DiagnosticLog.cs) sanitiza quebras de linha e limita o tamanho da linha, mas não mascara dados. [MainWindow.xaml.cs](./desktop/KOpt.Desktop/MainWindow.xaml.cs) encaminha stdout/stderr do backend. [GameSessionMonitor.cs](./backend/KOpt.Api/Services/GameSessionMonitor.cs) registra executável/PID, e [PreferencesStore.cs](./backend/KOpt.Api/Services/PreferencesStore.cs) registra caminhos/detalhes de exceção em erros de armazenamento. |

## Verificações negativas

- Não foi encontrado registro explícito do token efêmero usado para encerrar o
  backend, de cabeçalhos HTTP ou de corpos de requisição nos caminhos
  examinados.
- A configuração registrada inclui o caminho de preferências, não uma
  exportação geral das variáveis de ambiente ou de toda a configuração.
- Nos dois logs recentes examinados não havia nomes de jogos/processos, PIDs,
  exceções ou credenciais.
- A documentação do pacote de diagnóstico já avisa que logs podem conter
  informações locais e orienta revisá-los e compartilhá-los somente em privado.

## Recomendação

Antes de enviar logs para suporte ou publicá-los, revisar e mascarar nomes de
usuário, caminhos, nomes de processos, PIDs e detalhes de exceções que não sejam
necessários para o diagnóstico. Não compartilhar logs publicamente sem essa
revisão. A mitigação de redação automática pode ser avaliada separadamente, com
testes que preservem os detalhes técnicos necessários ao diagnóstico.
