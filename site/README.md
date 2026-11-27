# The public Conduit site

Vite, React 19, TanStack Router and Query, the shared RealWorld stylesheet (`public/styles.css`), the default avatar. It calls the RealWorld surface (`/api/*`) of the host with the kit's
`createClientFor`, typed from the pinned `openapi/openapi.yml` (`npm run api:generate` writes `src/generated/schema.d.ts`), and reads the surface's `{"errors": {...}}` bodies with `parseError`.
The token is in `localStorage["jwtToken"]`; `window.__conduit_debug__` is the debug interface of the Playwright suite (`specs/e2e/SELECTORS.md`).

- `dev/site-up.sh` builds it for `SITE_API_URL` (default `http://localhost:8000/api`) and serves it on http://localhost:3000; `dev/site-down.sh` stops it. The host allows that origin in Development only.
- `npm run typecheck`, `npm test` (vitest), `npm run build` (a build by hand goes to `dist/`, which the served site does not use).
- `src/session.ts`: the sign-in (the kit's `AuthSession` plus the states `loading`, `authenticated`, `unauthenticated`, `unavailable`); `src/api.ts`: the client and the error lines; `src/router.tsx`: the routes;
  `src/markdown.tsx`: article bodies as React elements, never HTML. `/login` and `/register` take `?redirect=<a path of this site>` (checked by `authSearch`) to return to after success.
- The packages it ships and their licences: `THIRD-PARTY.md`.
