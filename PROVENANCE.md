# Provenance

The application in this repository is the output of the recorded agent runs below, and of nothing else, except for the one change by hand recorded at the end of this file. Each run's brief, tool calls, results, oracle history, cost, findings and interventions are under `agent/runs/<id>/` of the harness repository `eolent/eolent-realworld` (private for now); the commit of this repository that a run produced is in its `ACCEPTED` file from rw9 on.

- rw1: agent/runs/rw1-20261127T184719Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "secrets": "pass" )
- rw2: agent/runs/rw2-20261127T192416Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "secrets": "pass" )
- rw3: agent/runs/rw3-20261127T193343Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "secrets": "pass" )
- rw4: agent/runs/rw4-20261127T194718Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "secrets": "pass" )
- rw5: agent/runs/rw5-20261127T200604Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "conformance": "pass" "web": "pass" "secrets": "pass" )
- rw6: agent/runs/rw6-20261127T210131Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "conformance": "pass" "web": "pass" "site": "pass" "secrets": "pass" )
- rw7: agent/runs/rw7-20261127T212602Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "conformance": "pass" "web": "pass" "site": "pass" "secrets": "pass" )
- rw8: agent/runs/rw8-20261127T214256Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "conformance": "pass" "web": "pass" "site": "pass" "compose": "pass" "secrets": "pass" )
- rw9: agent/runs/rw9-20261127T225115Z (verify: "restore": "pass" "build": "pass" "test": "pass" "manifests": "pass" "oracle": "pass" "conformance": "pass" "web": "pass" "site": "pass" "compose": "pass" "secrets": "pass" )

## Change by hand: the published packages (2026-12-01)

The runs above built the application against `0.1.0-alpha.0` packages that were not published: the NuGet packages were a committed feed (`.nuget-feed/`, `build/eolent-feed/`) and the web kit was tarballs (`web/kit/`, `site/kit/`). `0.1.0-alpha.1` was published on 2026-12-01 (nuget.org, npm). This repository was then switched by hand, not by an agent run and not as a run's intervention, to those published packages:

- `EolentVersion` `0.1.0-alpha.0` to `0.1.0-alpha.1`; `nuget.config` names nuget.org only; the committed feeds and tarballs are removed; `@eolent/*` in `web/package.json` and `site/package.json` are `0.1.0-alpha.1` from npm; the lock files (`packages.lock.json`, `package-lock.json`) are regenerated; the Dockerfiles, CI and the documents that named the feeds say nuget.org and npm.
- **No source file of the application changed.** The only breaking change of the `0.1.0-alpha.1` changelog concerns the identity module, which this application does not use; the build (warnings as errors), the unit, architecture and integration tests, `--manifests=check`, the 13 Hurl files, the conformance suite, the admin and site checks, the 140 Playwright tests and the Compose check all pass on the published packages.
- The agent runs were not repeated on the published packages; a new baseline of runs against them is planned in the harness repository (`docs/plans/published-packages.md`).
