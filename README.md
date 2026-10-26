# K-OPT — Kernel & System Optimizer

![Plataforma](https://img.shields.io/badge/Plataforma-Windows%20x64-blue?style=for-the-badge&logo=windows)
![Tecnologia](https://img.shields.io/badge/.NET-10%20%7C%20WPF%20%2B%20WebView2-purple?style=for-the-badge&logo=dotnet)
![Arquitetura](https://img.shields.io/badge/Modo-Ring%203%20(User%20Mode)-success?style=for-the-badge)
![Testes](https://img.shields.io/badge/Testes-automatizados-brightgreen?style=for-the-badge)
![Licença](https://img.shields.io/badge/Licen%C3%A7a-Propriet%C3%A1ria-red?style=for-the-badge)

<p align="center">
  <img src="kopt.jpg" alt="Interface do K-OPT" width="850">
</p>

> **K-OPT** é um aplicativo Windows para monitoramento e configuração explícita de alguns recursos relacionados a jogos. O projeto combina uma interface HTML/CSS/JavaScript, um host desktop WPF com WebView2 e uma API local em C#/.NET. As operações de processos são limitadas e executadas em modo usuário (Ring 3); o aplicativo não instala um driver Ring 0.

---

### 📌 Recursos e estado atual

- [x] API local ASP.NET Core, acessível pelo próprio computador.
- [x] Host desktop WPF com WebView2, que inicia e encerra o backend junto com o aplicativo.
- [x] Consentimento do termo de uso antes de liberar os recursos da API.
- [x] Leitura de hardware e telemetria com indicação explícita de dados indisponíveis.
- [x] Leitura de frametime por RTSS Shared Memory V2 e, quando disponível, ETW/PresentMon.
- [x] Inventário de processos e monitoramento de jogos cadastrados.
- [x] Sessão de jogo iniciada explicitamente, com opções de afinidade e prioridade para o processo do jogo.
- [x] Alguns ajustes permitidos, com confirmação, registro do estado original e tentativa de restauração.
- [x] Avaliação de upgrades que não recomenda peças enquanto faltarem evidências suficientes.
- [ ] Instalador final, assinatura digital e processo completo de instalação, atualização e desinstalação.

Os recursos dependem do Windows, das permissões disponíveis e das fontes de dados instaladas. Uma leitura ausente ou incompatível é apresentada como indisponível; não deve ser interpretada como zero.

---

## 💻 Pré-requisitos

* **Sistema operacional:** Windows x64.
* **.NET SDK:** versão 10.0.401 ou uma versão compatível com o arquivo `global.json`.
* **WebView2 Runtime Evergreen:** necessário para abrir a interface desktop.
* **RTSS (RivaTuner Statistics Server) [Opcional]:** pode fornecer amostras de frametime. Se não houver fonte compatível, o aplicativo informa a indisponibilidade.
* **Node.js [para testes do frontend]:** necessário para executar os testes JavaScript.

O pacote portátil publicado inclui o runtime .NET, mas ainda requer o WebView2 Runtime Evergreen. Não é um instalador e o executável não é assinado digitalmente.

---

## 🚀 Executando e compilando

### Executar o aplicativo desktop

Na raiz do repositório, execute:

```powershell
dotnet run --project .\desktop\KOpt.Desktop\KOpt.Desktop.csproj
```

O host inicia o backend local em uma porta loopback disponível e carrega a interface no WebView2.

### Compilar e testar

```powershell
dotnet restore .\backend\KOpt.sln
dotnet build .\backend\KOpt.sln
dotnet test .\backend\KOpt.sln
npm test
```

### Gerar o pacote portátil Windows x64

```powershell
.\scripts\publish-win-x64.cmd
```

O script gera a publicação e o pacote ZIP em `dist`. A publicação portátil não substitui um instalador.

---

## ☕ Usando o K-OPT

1. **Aceite do termo de uso**
   * Na primeira execução, leia e aceite o termo para liberar os recursos conectados à API.
   * O backend registra a versão e o horário do aceite no perfil Windows em que está sendo executado.
   * Se a API estiver desativada, a simulação da interface não habilita operações reais nem registra um aceite persistente.
2. **Jogos e Modo Jogo**
   * Cadastre o nome do executável do jogo e habilite o monitoramento, se desejar.
   * A detecção observa os processos cadastrados. Para aplicar afinidade ou prioridade, é necessário iniciar uma sessão explicitamente pela interface.
   * As ações ficam limitadas ao processo do jogo. O K-OPT não suspende nem encerra processos secundários.
3. **Ajustes do Windows**
   * Cada ajuste disponível exige confirmação e utiliza um fluxo específico com registro do estado anterior.
   * HAGS pode solicitar a confirmação do Windows (UAC) e pode exigir reinicialização. A alteração do valor não comprova que o driver ativou o recurso.
   * Ajustes indisponíveis permanecem bloqueados; não tente contornar esses bloqueios.
4. **Hardware e telemetria**
   * A CPU e o frametime podem ser apresentados quando suas fontes estão disponíveis.
   * Frametime usa RTSS Shared Memory V2 e pode recorrer a eventos ETW/PresentMon.
   * GPU, sensores, cache L3 por processo e outras métricas podem permanecer indisponíveis neste ambiente.
5. **Avaliação de upgrades**
   * A avaliação mostra evidências e dados ausentes. Ela não recomenda a compra de peças quando as medidas não sustentam uma conclusão.

---

## ⚠️ Limitações importantes

- O K-OPT não garante compatibilidade com todos os jogos ou sistemas anti-cheat. Se um jogo bloquear a leitura ou as ações de processos, o recurso pode falhar; não há promessa de ausência de interferência ou de banimento.
- A restauração de afinidade, prioridade ou ajustes do Windows é persistida e verificada quando possível, mas não é uma garantia absoluta em caso de falha do sistema, energia, armazenamento, permissões ou encerramento forçado.
- Não há driver Ring 0, leitura de PMU por processo, nem suspensão ou encerramento de processos secundários.
- O aplicativo não promete ganhos fixos de FPS, redução de ping ou melhoria de frametime.
- Administrador é solicitado apenas para operações que requerem elevação, como certos fluxos de configuração do Windows.

---

## 📫 Problemas e suporte

O repositório é privado e o código é proprietário. Solicite acesso ao titular antes de colaborar. Ao relatar um problema, informe a versão do Windows e os passos para reproduzi-lo. Revise e remova dados pessoais dos logs antes de compartilhá-los; eles podem conter nomes de processos, PIDs, caminhos locais e detalhes de exceções.

---

## 📝 Licença e direitos autorais

O K-OPT é software proprietário. Consulte o arquivo [LICENSE](LICENSE) para os termos aplicáveis. A licença do K-OPT não substitui as licenças dos componentes de terceiros incluídos ou utilizados pelo projeto.

