import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { AuthProvider } from "@eolent/core/react";
import { auth } from "./app.tsx";
import { debugInterface } from "./auth.ts";
import type { AuthStatus } from "./auth.ts";
import { router } from "./router.tsx";

declare global {
  interface Window {
    __conduit_debug__?: {
      getToken: () => string | null;
      getAuthState: () => AuthStatus;
      getCurrentUser: () => { username: string; email: string; bio: string | null; image: string | null; token: string } | null;
    };
  }
}

window.__conduit_debug__ = debugInterface(auth, window.localStorage);
void auth.start();

// No automatic retries: a failure is shown at once (the error pages and the e2e error suites expect it), and a page is fetched again when it is opened again.
const queries = new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false, staleTime: 0 } } });

const root = document.getElementById("root");
if (root !== null) {
  createRoot(root).render(
    <StrictMode>
      <QueryClientProvider client={queries}>
        <AuthProvider session={auth}>
          <RouterProvider router={router} />
        </AuthProvider>
      </QueryClientProvider>
    </StrictMode>,
  );
}
