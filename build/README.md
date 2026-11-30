# build/

What the application's own CI needs besides the application:

- `fetch-realworld.sh`, `realworld-ref.txt`: the pinned RealWorld commit whose Hurl files and end-to-end specs are the oracle.
- `oracle-files.txt`, `e2e-files.txt`: the Hurl files and Playwright files CI runs.
- `oracle.sh`, `e2e.sh`, `api-proxy.mjs`: the runners of those suites. The harness repository (`eolent/eolent-realworld`) keeps its own copies, which the agent had on its path; if one is changed here, change the other.
- `hub-ref.txt`: the pinned commit of the documents that hold Eolent's conformance suite.
- `eolent-feed/`: the Eolent packages built from the pinned commit of eolent-dotnet, until they are on nuget.org (see its README).
