// A local TLS proxy for the end-to-end run: two spec files of the pinned RealWorld commit mock the browser's requests to https://api.realworld.show/api, so the site under test must call that address;
// the browser is told (--host-resolver-rules) that the name lives on 127.0.0.1:8443, and this proxy forwards what the mocks let through to the application on localhost:8000.
// Usage: node api-proxy.mjs <key.pem> <cert.pem> [listen-port] [target-port]
import { createServer } from "node:https";
import { request } from "node:http";
import { readFileSync } from "node:fs";

const [keyFile, certFile, listen = "8443", target = "8000"] = process.argv.slice(2);
const server = createServer({ key: readFileSync(keyFile), cert: readFileSync(certFile) }, (req, res) => {
  const upstream = request({ host: "127.0.0.1", port: Number(target), path: req.url, method: req.method, headers: { ...req.headers, host: `localhost:${target}` } }, (up) => {
    res.writeHead(up.statusCode ?? 502, up.headers);
    up.pipe(res);
  });
  upstream.on("error", () => { res.writeHead(502); res.end(); });
  req.pipe(upstream);
});
server.listen(Number(listen), "127.0.0.1", () => console.log(`proxy on ${listen}`));
