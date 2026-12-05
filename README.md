# SmartTV PC

Smart TV completa para Windows em **um único executável (`SmartTV.exe`)**, controlada pelo celular via web (`/controle`), com **5 streamings integrados** (YouTube Modo TV, Netflix, Prime Video, Disney+ e Max) e **auto-update público via GitHub Releases**.

## Documentação
- [O que é o projeto, como usar e estado atual](docs/PROJETO_E_USO.md)
- [Como subir atualizações no GitHub (Auto-Update)](docs/COMO_ATUALIZAR.md)

## Estrutura do Repositório
- `desktop/` — App Windows em C# + .NET 10 + WPF + WebView2 (`SmartTV.exe`)
- `remote-web/` — Controle remoto mobile PWA `/controle` (Next.js + Tailwind — Vercel)
- `relay-server/` — Servidor WebSocket Relay (Node.js + Express + `ws` — Render)
- `shared/protocol.json` — Contrato compartilhado de mensagens WebSocket
- `.github/workflows/auto-release.yml` — Build e publicação automática do `SmartTV.exe`
