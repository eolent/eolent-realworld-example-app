import { AuthProvider } from "@eolent/core/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { useEffect, useState, type ReactNode } from "react";
import { createSiteRouter } from "./router";
import type { SiteSession } from "./session";

/** How often the site tries the server again while it cannot confirm the stored token's user. */
const reconnectEvery = 15_000;

export function createQueryClient(): QueryClient {
  // No automatic retry: a failure is shown at once with a "Try again"; the pages refetch when the user or the page changes.
  return new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false, staleTime: 10_000 } } });
}

export function App(props: { readonly session: SiteSession; readonly router?: ReturnType<typeof createSiteRouter>; readonly queryClient?: QueryClient }): ReactNode {
  const [router] = useState(() => props.router ?? createSiteRouter());
  const [queries] = useState(() => props.queryClient ?? createQueryClient());
  const { session } = props;
  useEffect(() => {
    void session.start();
    const timer = window.setInterval(() => {
      if (session.snapshot().state === "unavailable") {
        void session.start();
      }
    }, reconnectEvery);
    return () => window.clearInterval(timer);
  }, [session]);
  return (
    <AuthProvider session={session}>
      <QueryClientProvider client={queries}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </AuthProvider>
  );
}
