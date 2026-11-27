# RealWorld admin (web)

The admin screens of RealWorld over the **native** API (`/api/v1`): Vite and React on the Eolent kit (`@eolent/shell`, `core`, `ui`, `api-client`). It is not the RealWorld site (Conduit); that one is a later stage.

- **Sign-in**: `src/session.ts` is an `AuthSession` (the kit's contract) over RealWorld's own login, `POST /api/users/login`. There is no identity provider and no setting. The token lives in `sessionStorage`; the session does not renew (the host's token lasts a day) and ends with "Your session has ended".
- **What a person sees** comes from `GET /api/v1/me/access`: a member sees Articles and Comments; a moderator also Accounts, and a remove action on every article and comment (gated by `Conduit.Articles.Moderate` / `Conduit.Comments.Moderate`, never by `Delete`).
- **Screens**: `src/modules/conduit/` was written by `eolent entity add --ui` (in a scratch copy, because the entities already existed; see `NOTES.md`) and then edited: no account create, a read-only comment, a remove action (`remove.tsx`).
- **Kit packages**: the `@eolent/*` tarballs are in `kit/` (they are not on npm yet); `package.json` points at them with `file:kit/...`, which the `Dockerfile` also uses.

```bash
npm install
dev/up.sh                         # from the solution folder: the host on http://localhost:8000
npm run dev                       # http://localhost:5173, proxying /api and /openapi to http://localhost:8000 (EOLENT_API_URL changes it)
eolent web sync                   # from the solution folder: the host's OpenAPI description -> openapi/v1.json -> src/generated
```

Checks: `npm run typecheck`, `npm test`, `npm run build`.
