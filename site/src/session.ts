// The sign-in of the site: the kit's AuthSession (so @eolent/core/react's AuthProvider and useAuthUser carry it) over RealWorld's own login and registration, plus the four states the selectors contract
// names. The token lives in localStorage["jwtToken"] (the frontend specification); the password is never stored.
//
// At start the session asks GET /api/user with the stored token:
//   - a user comes back: authenticated (and the fresh token the host sends replaces the stored one);
//   - a 4xx: the token is no good: it is dropped, unauthenticated;
//   - a 5xx, a network failure, or an answer that is not a user (empty, not JSON): unavailable. The token is kept, the site browses anonymously and says "Connecting…", and tries again now and then.
import type { AuthSession, AuthUser } from "@eolent/core";
import { ApiError } from "@eolent/api-client";
import { createConduitClient, isUser, type ConduitClient, type User } from "./api";

export type AuthState = "authenticated" | "unauthenticated" | "unavailable" | "loading";

export interface SessionSnapshot {
  readonly state: AuthState;
  readonly user: User | null;
}

export interface UserChanges {
  readonly username?: string;
  readonly email?: string;
  readonly password?: string;
  readonly bio?: string | null;
  readonly image?: string | null;
}

/** The session of the site: the kit's contract and what the pages need besides. */
export interface SiteSession extends AuthSession {
  readonly snapshot: () => SessionSnapshot;
  /** The stored token, whatever the state (the debug interface reads it). */
  readonly storedToken: () => string | null;
  /** Reads the stored token's user from the API (at start, and for "try again"). */
  readonly start: () => Promise<void>;
  readonly login: (email: string, password: string) => Promise<void>;
  readonly register: (username: string, email: string, password: string) => Promise<void>;
  readonly update: (changes: UserChanges) => Promise<User>;
  /** The client of the API, sending the token while a user is confirmed. */
  readonly client: ConduitClient;
}

export const tokenKey = "jwtToken";

export interface SiteSessionOptions {
  readonly baseUrl: string;
  readonly storage?: Pick<Storage, "getItem" | "setItem" | "removeItem">;
  readonly fetch?: typeof fetch;
}

export function isSiteSession(session: AuthSession): session is SiteSession {
  return typeof (session as Partial<SiteSession>).snapshot === "function";
}

/** Creates the session of the site. */
export function createSiteSession(options: SiteSessionOptions): SiteSession {
  const storage = options.storage ?? window.localStorage;
  const listeners = new Set<() => void>();
  let current: SessionSnapshot = { state: storage.getItem(tokenKey) ? "loading" : "unauthenticated", user: null };
  let ended = false;
  let generation = 0;

  const storedToken = (): string | null => storage.getItem(tokenKey);
  const set = (next: SessionSnapshot): void => {
    current = next;
    for (const listener of [...listeners]) {
      listener();
    }
  };
  const client = createConduitClient({
    baseUrl: options.baseUrl,
    getToken: () => (current.state === "authenticated" ? (storedToken() ?? undefined) : undefined),
    ...(options.fetch ? { fetch: options.fetch } : {}),
  });
  const signedIn = (user: User): void => {
    storage.setItem(tokenKey, user.token);
    ended = false;
    set({ state: "authenticated", user });
  };
  const signedOut = (): void => {
    storage.removeItem(tokenKey);
    set({ state: "unauthenticated", user: null });
  };

  const start = async (): Promise<void> => {
    const token = storedToken();
    const mine = ++generation;
    if (!token) {
      set({ state: "unauthenticated", user: null });
      return;
    }
    if (current.state !== "unavailable") {
      set({ state: "loading", user: null });
    }
    let next: SessionSnapshot;
    try {
      // The state is not "authenticated" yet, so the client adds no token: the stored one goes in explicitly.
      const answer: unknown = await client.get("/user", { headers: { authorization: `Token ${token}` } });
      const user = typeof answer === "object" && answer !== null ? (answer as { user?: unknown }).user : undefined;
      next = isUser(user) ? { state: "authenticated", user } : { state: "unavailable", user: null };
    } catch (error) {
      next = error instanceof ApiError && error.status >= 400 && error.status < 500 ? { state: "unauthenticated", user: null } : { state: "unavailable", user: null };
    }
    if (mine !== generation) {
      return; // a sign-in or sign-out happened meanwhile; it wins
    }
    if (next.state === "authenticated" && next.user) {
      signedIn(next.user);
    } else if (next.state === "unauthenticated") {
      ended = true;
      signedOut();
    } else {
      set(next);
    }
  };

  const take = (answer: unknown): User => {
    const user = typeof answer === "object" && answer !== null ? (answer as { user?: unknown }).user : undefined;
    if (!isUser(user)) {
      throw new ApiError({ type: "urn:realworld:error", title: "Not a user", status: 200, code: "RealWorld.Unexpected", traceId: "" });
    }
    generation++;
    signedIn(user);
    return user;
  };

  const session: SiteSession = {
    client,
    snapshot: () => current,
    storedToken,
    start,
    getToken: () => Promise.resolve(current.state === "authenticated" ? (storedToken() ?? undefined) : undefined),
    getUser: (): AuthUser | undefined => (current.user ? { subject: current.user.username, name: current.user.username, email: current.user.email } : undefined),
    signIn: () => Promise.resolve(),
    completeSignIn: () => Promise.resolve(undefined),
    signOut: () => {
      generation++;
      ended = false;
      signedOut();
      return Promise.resolve();
    },
    hasEnded: () => ended,
    invalidate: () => {
      generation++;
      ended = true;
      signedOut();
      return Promise.resolve();
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    login: async (email, password) => {
      take(await client.post("/users/login", { body: { user: { email, password } } }));
    },
    register: async (username, email, password) => {
      take(await client.post("/users", { body: { user: { username, email, password } } }));
    },
    update: async (changes) => take(await client.put("/user", { body: { user: changes } })),
  };
  return session;
}

/** The interface the Playwright suite reads (`window.__conduit_debug__`, SELECTORS.md). */
export interface ConduitDebug {
  getToken(): string | null;
  getAuthState(): AuthState;
  getCurrentUser(): { username: string; email: string; bio: string | null; image: string | null; token: string } | null;
}

export function debugInterface(session: SiteSession): ConduitDebug {
  return {
    getToken: () => session.storedToken(),
    getAuthState: () => session.snapshot().state,
    getCurrentUser: () => {
      const user = session.snapshot().user;
      return user ? { username: user.username, email: user.email, bio: user.bio, image: user.image, token: user.token } : null;
    },
  };
}
