# Como Subir Atualizações no GitHub (Auto-Update do SmartTV.exe)

Este guia explica **exatamente o que o projeto usa** e **como publicar uma nova atualização** para que qualquer usuário com o `SmartTV.exe` clique em **"Verificar atualizações"** e o app se atualize e reinicie sozinho — sem ninguém precisar baixar o `.exe` manualmente de novo.

---

## 1. O que o Sistema de Atualização Usa

| Componente | Tecnologia / Endereço | Função |
| :--- | :--- | :--- |
| **Repositório** | `https://github.com/DevViniciusAlves/smartTV` (branch `main`) | Código-fonte completo do projeto |
| **CI/CD Automático** | **GitHub Actions** (`.github/workflows/auto-release.yml`) | Compila o `SmartTV.exe` na nuvem (Windows x64) a cada push em `desktop/` |
| **Versionamento** | `desktop/VERSION` (ex: `1.0`) + incremento automático de patch (`v1.0.1`, `v1.0.2`, ...) | Gera uma versão única para cada atualização |
| **Distribuição Pública** | **GitHub Releases** + **CDN direta** (`releases/latest/download/latest.json`) | Entrega o manifest e o `.exe` **sem limite de 60 req/h da API do GitHub** |
| **Integridade** | Hash **SHA-256** gerado no CI e validado no `SmartTV.exe` | Garante que o arquivo baixado não está corrompido |
| **Troca no PC** | **Substituição Atômica** (`SmartTV.exe` -> `SmartTV.exe.old` -> novo `SmartTV.exe`) | Mantém **apenas 1 único `.exe`** na pasta do usuário |

---

## 2. Como Subir uma Atualização (Passo a Passo)

### Fluxo Normal (99% das vezes)
Sempre que você alterar qualquer arquivo dentro de `desktop/`:

```powershell
# 1. Verifique os arquivos alterados
git status

# 2. Adicione as alterações
git add .

# 3. Faça o commit com uma mensagem clara (ela vai aparecer nas notas da atualização!)
git commit -m "feat: melhoria no controle remoto e no OSD de volume"

# 4. Envie para a branch main
git push origin main
```

**Pronto! Você não precisa criar tag manual nem subir `.exe` na mão.**

### O que acontece automaticamente após o `git push origin main`:
1. O **GitHub Actions** detecta que houve mudança em `desktop/**`.
2. Ele lê a versão base em `desktop/VERSION` (ex: `1.0`), consulta a última tag `v1.0.X` e calcula a próxima (`v1.0.(X+1)`).
3. Compila o `SmartTV.exe` em modo **Single-File Self-Contained (`win-x64`)** com a nova versão embutida no binário.
4. Calcula o **SHA-256** do `SmartTV.exe` e gera o arquivo `latest.json`.
5. Publica automaticamente uma **GitHub Release** pública contendo `SmartTV.exe` e `latest.json`.
6. Em cerca de 2 a 4 minutos, qualquer PC com o `SmartTV.exe` aberto já consegue clicar em **"Verificar atualizações"**, baixar a nova versão, reiniciar sozinho e abrir atualizado!

---

## 3. Como Mudar a Versão Maior (ex: de `1.0.x` para `1.1.0` ou `2.0.0`)

1. Abra o arquivo `desktop/VERSION`.
2. Altere `1.0` para `1.1` (ou `2.0`).
3. Faça `git add desktop/VERSION`, `git commit -m "chore: iniciar série 1.1"` e `git push origin main`.
4. O GitHub Actions automaticamente publicará `v1.1.0` (e nos próximos pushes `v1.1.1`, `v1.1.2`, etc.).

---

## 4. Como Forçar uma Release Manualmente (Opcional)

Se quiser gerar uma nova release sem alterar arquivos em `desktop/`:
1. Acesse `https://github.com/DevViniciusAlves/smartTV/actions`.
2. Clique no workflow **Auto Release SmartTV Desktop**.
3. Clique em **Run workflow** -> **Run workflow** na branch `main`.

---

## 5. Atualizações do Controle Web (Vercel) e Relay Server (Render)

- **Vercel (`remote-web/`)**: conectada à branch `main` (Root Directory: `remote-web`). Todo `git push origin main` que altere `remote-web/` faz deploy automático do `/controle`.
- **Render (`relay-server/`)**: conectada à branch `main` (Root Directory: `relay-server`). Todo `git push origin main` que altere `relay-server/` faz deploy automático do servidor WebSocket.

---

## 6. Boas Práticas Antes de Dar Push

- **Nunca commite `SmartTV.exe` no Git** (ele já está no `.gitignore` — quem gera e publica o `.exe` oficial é o GitHub Actions).
- Escreva mensagens de commit claras (`feat:`, `fix:`, `ui:`), pois elas compõem o changelog exibido na tela de atualizações do app.
- Certifique-se de que o repositório `DevViniciusAlves/smartTV` esteja **Público** para que usuários finais possam baixar atualizações sem autenticação.
