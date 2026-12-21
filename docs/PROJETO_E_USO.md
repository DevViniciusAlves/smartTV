# SmartTV PC — O que é, Como Usar e Estado Atual

## 1. O que é o Projeto

O **SmartTV** transforma um PC Windows em uma **Smart TV completa**, executada a partir de **um único arquivo executável (`SmartTV.exe`)**, controlada com precisão pelo **celular** através da rota web `/controle`.

### Componentes do Sistema
1. **`desktop/` (`SmartTV.exe` — C# + .NET 10 + WPF + WebView2)**
   - Interface fullscreen estilo Smart TV (tema escuro, foco direcional nítido, HUD transparente acima de vídeos).
   - **5 Streamings integrados internamente** (sem abrir navegador externo, com contas salvas em `%LocalAppData%\SmartTV\WebView2Profile`):
     - **YouTube (Modo TV)**
     - **Netflix**
     - **Prime Video**
     - **Disney+**
     - **Max**
   - Controle exato de **Volume do Windows (0–100)** via NAudio com OSD em tela.
   - Controle de **Brilho da tela (0–100)** pelo botão `Brilho` ao lado de `Menu` no celular (modal com barra arrastável): brilho real do monitor via DDC/CI quando suportado, senão overlay escuro sobre a janela do SmartTV, com OSD em tela e valor persistido/sincronizado.
   - **Bloqueio de teclado e mouse** ao usar o controle remoto (com desbloqueio seguro via celular ou segurando `ESC` por 3s / `Ctrl+Shift+Alt+U`).
   - **Auto-Update embutido** conectado às GitHub Releases (`DevViniciusAlves/smartTV`).
2. **`remote-web/` (`/controle` — Next.js + Tailwind CSS na Vercel)**
   - Controle remoto PWA para celular com D-Pad preciso (`onPointerDown` + auto-repeat), Volume `+`/`-`/`Mute` sincronizado, atalhos diretos para os 5 streamings, teclado remoto, touchpad e botão de travar/destravar o PC.
   - Pareamento por código de 6 dígitos (ou QR Code) salvo permanentemente no celular.
3. **`relay-server/` (Node.js + Express + WebSocket na Render)**
   - Servidor relay leve em tempo real (`WSS`) com endpoint `/health` e heartbeat de 25s.
   - Autenticação stateless via HMAC validada pela própria TV — o pareamento sobrevive mesmo quando a Render reinicia ou hiberna.

---

## 2. Como Usar

### A. Na TV (PC Windows)
1. Execute **`SmartTV.exe`**.
2. Na tela inicial, clique em **`Conexão`** no topo direito (ou aguarde o código de pareamento).
3. Anote o **código de 6 dígitos** ou aponte a câmera do celular para o **QR Code**.
4. Escolha qualquer um dos 5 streamings na tela inicial. Na primeira vez, faça login na sua conta (usando o botão **Modo Login** no celular ou o teclado do PC) — a conta ficará salva para sempre.
5. Para atualizar no futuro, clique em **`Atualizar`** -> **`Verificar atualizações`**.

### B. No Celular (`/controle`)
1. Abra `https://<seu-dominio>.vercel.app/controle` no navegador do celular (ou escaneie o QR Code na TV).
2. Digite o código de 6 dígitos exibido na TV.
3. O celular exibe **`CONECTADO`** e salva a conexão permanentemente — nas próximas vezes reconecta sozinho!
4. Use as setas, `OK`, `Voltar`, `Início`, `Menu`, `Brilho` (arraste a barra para ajustar o brilho da TV), `Vol +/-`, `Mute` e os atalhos dos 5 streamings.

### C. Atalhos de Segurança no PC
- **Destravar Mouse/Teclado de emergência**: segure **`ESC` por 3 segundos** ou pressione **`Ctrl + Shift + Alt + U`**.
- **Menu do Windows**: `Ctrl + Alt + Del` funciona normalmente a qualquer momento.

---

## 3. Deploy em Produção (Vercel + Render + GitHub)

1. **Render (`relay-server/`)**:
   - Crie um **Web Service** apontando para `DevViniciusAlves/smartTV`, Root Directory `relay-server` (ou use o `render.yaml`).
   - Configure um ping gratuito (ex: `cron-job.org` ou UptimeRobot) em `https://<seu-relay>.onrender.com/health` a cada 10 minutos para evitar hibernação no plano free.
2. **Vercel (`remote-web/`)**:
   - Importe `DevViniciusAlves/smartTV`, Root Directory `remote-web`.
   - Defina a variável de ambiente:
     - `NEXT_PUBLIC_WS_URL=wss://<seu-relay>.onrender.com`
3. **GitHub Actions (`.github/workflows/auto-release.yml`)**:
   - Já configurado! Todo `git push origin main` que alterar `desktop/` gera e publica o `SmartTV.exe` automaticamente.

---

## 4. Estado Atual do Projeto

- **Fase atual**: **100% Concluído e Validado** por todos os 5 agentes (`relay-dev`, `remote-dev`, `desktop-core`, `desktop-ui`, `devops-qa`).
- **Módulos**:
  - [x] `relay-server/` — Servidor WebSocket Relay (Render) — `npm run build` e `npm test` (2/2 E2E) aprovados.
  - [x] `remote-web/` — Controle Remoto PWA `/controle` (Vercel) — `npm run build` aprovado.
  - [x] `desktop/` Core & Services — Protocolo, WSS/HMAC, Volume NAudio, Input Lock, Auto-Update.
  - [x] `desktop/` UI & WebView2 — Interface Smart TV, HUD Overlay, 5 Streamings, Spatial Nav.
  - [x] `.github/workflows/auto-release.yml` — CI/CD Automático + Build `SmartTV.exe` (`e:\SmartTV\release\SmartTV.exe` gerado com sucesso em modo single-file self-contained `win-x64`, 72,4 MB, 0 erros).
