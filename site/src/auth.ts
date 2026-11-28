// Who is signed in. The token lives in localStorage["jwtToken"] (the frontend specification); at start the app asks GET /api/user:
//   a 4xx answer means the token is no good: it is dropped and the visitor is anonymous;
//   a 5xx, a network failure or an unreadable answer means the API is unavailable: the token is kept, the site says "Connecting…" and can retry.
// The session is also an AuthSession of @eolent/core, so the kit's React bindings (AuthProvider, useAuthSession, useAuthUser) can carry it.
import { ApiError } from "@eolent/api-client";
import type { AuthSession, AuthUser } from "@eolent/core";
import type { Api, User } from "./api/client.ts";
import { tokenKey } from "./api/client.ts";

export type AuthStatus = "loading" | "authenticated" | "unauthenticated" | "unavailable";

export interface AuthSnapshot {
  readonly status: AuthStatus;
  readonly user: User | null;
}

export interface ConduitAuth extends AuthSession {
  readonly snapshot: () => AuthSnapshot;
  /** Reads the token and asks the API who it belongs to. */
  readonly start: () => Promise<void>;
  /** After a sign-in, a registration or a change of the user: keeps the user and its (new) token. */
  readonly signedIn: (user: User) => void;
}

/** Whether an answer to GET /api/user says the token is no good (4xx), rather than that the API could not answer. */
export function rejectsToken(error: unknown): boolean {
  return error instanceof ApiError && error.status >= 400 && error.status < 500;
}

export function createAuth(api: Api, storage: Storage): ConduitAuth {
  const listeners = new Set<() => void>();
  let state: AuthSnapshot = { status: storage.getItem(tokenKey) === null ? "unauthenticated" : "loading", user: null };
  const set = (next: AuthSnapshot): void => {
    state = next;
    for (const listener of listeners) {
      listener();
    }
  };
  const token = (): string | undefined => storage.getItem(tokenKey) ?? undefined;
  const authUser = (): AuthUser | undefined => (state.user === null ? undefined : { subject: state.user.username, name: state.user.username, email: state.user.email });
  let cachedUser: AuthUser | undefined;
  let cachedFor: User | null = null;

  return {
    snapshot: () => state,
    getToken: () => Promise.resolve(token()),
    getUser: () => {
      if (cachedFor !== state.user) {
        cachedFor = state.user;
        cachedUser = authUser();
      }
      return cachedUser;
    },
    // A RealWorld sign-in is a form of the site (/login): there is no redirect to make.
    signIn: () => Promise.resolve(),
    completeSignIn: () => Promise.resolve(undefined),
    signOut: () => {
      storage.removeItem(tokenKey);
      set({ status: "unauthenticated", user: null });
      return Promise.resolve();
    },
    hasEnded: () => false,
    invalidate: () => {
      storage.removeItem(tokenKey);
      set({ status: "unauthenticated", user: null });
      return Promise.resolve();
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    start: async () => {
      if (token() === undefined) {
        set({ status: "unauthenticated", user: null });
        return;
      }
      if (state.status !== "loading") {
        set({ status: "loading", user: state.user });
      }
      try {
        const answer = (await api.get("/user")) as { user?: User } | undefined;
        if (answer?.user === undefined || typeof answer.user.username !== "string") {
          set({ status: "unavailable", user: null });
          return;
        }
        if (typeof answer.user.token === "string" && answer.user.token.length > 0) {
          storage.setItem(tokenKey, answer.user.token);
        }
        set({ status: "authenticated", user: answer.user });
      } catch (error) {
        if (rejectsToken(error)) {
          storage.removeItem(tokenKey);
          set({ status: "unauthenticated", user: null });
        } else {
          set({ status: "unavailable", user: null });
        }
      }
    },
    signedIn: (user) => {
      storage.setItem(tokenKey, user.token);
      set({ status: "authenticated", user });
    },
  };
}

/** window.__conduit_debug__ of the selectors contract. */
export function debugInterface(auth: ConduitAuth, storage: Storage) {
  return {
    getToken: (): string | null => storage.getItem(tokenKey),
    getAuthState: (): AuthStatus => auth.snapshot().status,
    getCurrentUser: () => {
      const user = auth.snapshot().user;
      return user === null ? null : { username: user.username, email: user.email, bio: user.bio, image: user.image, token: storage.getItem(tokenKey) ?? user.token };
    },
  };
}
