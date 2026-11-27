// The React side of the session: the kit's AuthProvider carries it (@eolent/core/react), these hooks read the parts that the kit's AuthUser does not have (the state and the image).
import { useAuthSession } from "@eolent/core/react";
import { useSyncExternalStore } from "react";
import { isSiteSession, type SessionSnapshot, type SiteSession } from "./session";

/** The site's session from the kit's AuthProvider. */
export function useSiteSession(): SiteSession {
  const session = useAuthSession();
  if (!isSiteSession(session)) {
    throw new Error("The AuthProvider of the site must carry the site's session (createSiteSession).");
  }
  return session;
}

/** The state of the session and its user; re-renders when they change. */
export function useSessionState(): SessionSnapshot {
  const session = useSiteSession();
  return useSyncExternalStore(session.subscribe, session.snapshot, session.snapshot);
}

/** The client of the API. */
export function useClient(): SiteSession["client"] {
  return useSiteSession().client;
}
