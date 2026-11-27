# Third-party packages of the public site

The packages that the built site (`site/`) ships to the browser, with their licences (`npm ls --omit=dev --all`). Development tools (Vite, TypeScript, Vitest, Testing Library, jsdom,
openapi-typescript) are not shipped and are the same as in `web/`.

| Package | Version | Licence | Why |
|---|---|---|---|
| @eolent/api-client | 0.1.0-alpha.0 | Apache-2.0 | the typed client of the RealWorld surface (vendored tarball in `kit/`) |
| @eolent/core | 0.1.0-alpha.0 | Apache-2.0 | the `AuthSession` contract and its React provider (vendored tarball in `kit/`) |
| react, react-dom | 19.3.1 | MIT | the UI |
| scheduler | 0.28.0 | MIT | dependency of react-dom |
| @tanstack/react-router | 1.170.46 | MIT | routing (decision 10 of the brief) **new in RW6** |
| @tanstack/router-core, @tanstack/history | 1.171.39, 1.162.5 | MIT | dependencies of the router **new in RW6** |
| @tanstack/react-store, @tanstack/store | 0.11.4, 0.11.3 | MIT | dependencies of the router **new in RW6** |
| cookie-es, seroval, seroval-plugins | 3.1.1, 1.8.2, 1.8.0 | MIT | dependencies of the router (server rendering; unused here) **new in RW6** |
| isbot | 5.2.4 | Unlicense | dependency of the router **new in RW6** |
| @tanstack/react-query, @tanstack/query-core | 5.108.4 | MIT | server state (decision 10 of the brief) **new in RW6** |
| use-sync-external-store | 1.7.0 | MIT | dependency of the router's store |

Not packages but loaded by `index.html` as the frontend specification does: the Ionicons 2.0.1 stylesheet (cdnjs, MIT) and the Source Sans Pro and Lora fonts (Google Fonts, SIL OFL 1.1).
The stylesheet (`public/styles.css`) and the default avatar (`public/default-avatar.svg`) are unchanged copies of the pinned RealWorld commit's `assets/` (MIT); their notice is `public/NOTICE.txt` (shipped with the built site) and `NOTICE` at the root of the repository.
