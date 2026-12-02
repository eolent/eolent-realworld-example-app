# Contributing to eolent-realworld-example-app

This repository follows the contribution rules of the hub: [CONTRIBUTING.md in eolent/eolent](https://github.com/eolent/eolent/blob/main/CONTRIBUTING.md). The points that matter here:

1. This application is the output of recorded agent runs ([PROVENANCE.md](PROVENANCE.md)); a change by hand is logged there. Keep pull requests small and focused on one change.
2. Sign off every commit with `git commit -s`. The DCO check in CI rejects commits without a `Signed-off-by` line ([ADR 0002](https://github.com/eolent/eolent/blob/main/docs/adr/0002-developer-certificate-of-origin.md)). For commits you already made: `git rebase --signoff main`, then `git push --force-with-lease` to your pull request branch (the rebase rewrites the commits, so a plain push is rejected; `main` itself does not accept force pushes).
3. Run the build with warnings as errors and the tests before opening a pull request (`dotnet restore --locked-mode`, `dotnet build -c Release -warnaserror`, `dotnet test`; the CI workflow shows the rest). The lock files are committed.
4. Never commit secrets, credentials or personal data.

By contributing, you agree that your contributions are licensed under the Apache License 2.0 (the two third-party files listed in [NOTICE](NOTICE) keep their own licence).
