import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { apiBaseUrl } from "./config";
import { createSiteSession, debugInterface, type ConduitDebug } from "./session";

declare global {
  interface Window {
    __conduit_debug__?: ConduitDebug;
  }
}

const session = createSiteSession({ baseUrl: apiBaseUrl });
window.__conduit_debug__ = debugInterface(session);

const root = document.getElementById("root");
if (root) {
  createRoot(root).render(
    <StrictMode>
      <App session={session} />
    </StrictMode>,
  );
}
