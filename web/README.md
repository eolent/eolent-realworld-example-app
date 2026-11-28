# RealWorld (web)

The web project of an Eolent application: Vite and React on the Eolent kit (`@eolent/shell`, `core`, `ui`, `api-client`). It signs the person in through `POST /api/users/login` of the host (the host issues its own tokens; `src/session.ts`), asks the host what the person may do (`GET /api/v1/me/access`) and shows the modules you register in `src/modules/index.ts`.

```bash
npm install
eolent web sync                   # the host's OpenAPI description -> openapi/v1.json -> the typed client (run from the solution folder)
npm run dev                       # http://localhost:5173, proxying /api to the host at http://localhost:8000 (dev/up.sh)
```

Screens for an entity: `eolent entity add <Entity> --module <Module> --ui` (from the solution folder). Checks: `npm run typecheck`, `npm test`, `npm run build`.
