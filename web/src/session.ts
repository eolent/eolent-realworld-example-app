// The sign-in of the admin: an AuthSession (the kit's interface, the only thing the rest of the application knows about authentication) that signs in through the RealWorld surface,
// POST /api/users/login, and keeps the host's token in sessionStorage. The host issues the token itself (there is no identity provider), so there is no redirect and no renewal:
// when the token expires or the host refuses it, the session has ended and the person signs in again.
import type { AuthSession, AuthUser } from "@eolent/core";

export interface PasswordSession extends AuthSession {
  /** Signs in with an e-mail address and a password; rejects with the message of the RealWorld error body. */
  readonly logIn: (email: string, password: string) => Promise<void>;
}

interface Stored {
  readonly token: string;
  readonly user: AuthUser;
  readonly expires: number;
}

const key = "realworld-admin-session";

/** The expiry of a JWT in milliseconds since the epoch, or 0 when it cannot be read. */
export function expiryOf(token: string): number {
  try {
    const payload = token.split(".")[1] ?? "";
    const json = JSON.parse(atob(payload.replace(/-/g, "+").replace(/_/g, "/"))) as { exp?: unknown };
    return typeof json.exp === "number" ? json.exp * 1000 : 0;
  } catch {
    return 0;
  }
}

/** The first message of a RealWorld error body (`{"errors": {"credentials": ["invalid"]}}`), as "credentials invalid". */
export function messageOf(body: unknown): string {
  const errors = (body as { errors?: Record<string, unknown> } | undefined)?.errors;
  if (errors !== undefined && typeof errors === "object") {
    const [field, messages] = Object.entries(errors)[0] ?? [];
    if (field !== undefined) {
      return `${field} ${Array.isArray(messages) ? messages.join(", ") : String(messages)}`;
    }
  }
  return "the sign-in failed";
}

export function createPasswordSession(options: { readonly baseUrl: string; readonly storage?: Storage; readonly fetch?: typeof fetch; readonly now?: () => number }): PasswordSession {
  const storage = options.storage ?? window.sessionStorage;
  const send = options.fetch ?? ((input: RequestInfo | URL, init?: RequestInit) => fetch(input, init));
  const now = options.now ?? (() => Date.now());
  const listeners = new Set<() => void>();
  let ended = false;
  let current: Stored | undefined = read();

  function read(): Stored | undefined {
    try {
      const text = storage.getItem(key);
      return text === null ? undefined : (JSON.parse(text) as Stored);
    } catch {
      return undefined;
    }
  }

  function set(next: Stored | undefined, hasEnded: boolean): void {
    current = next;
    ended = hasEnded;
    if (next === undefined) {
      storage.removeItem(key);
    } else {
      storage.setItem(key, JSON.stringify(next));
    }
    for (const listener of listeners) {
      listener();
    }
  }

  return {
    getToken: () => {
      if (current !== undefined && current.expires !== 0 && current.expires <= now()) {
        set(undefined, true);
      }
      return Promise.resolve(current?.token);
    },
    getUser: () => current?.user,
    // There is no provider to redirect to: the application shows the sign-in form whenever nobody is signed in.
    signIn: () => Promise.resolve(),
    completeSignIn: () => Promise.resolve(undefined),
    signOut: () => {
      set(undefined, false);
      return Promise.resolve();
    },
    hasEnded: () => ended,
    invalidate: () => {
      set(undefined, true);
      return Promise.resolve();
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    logIn: async (email, password) => {
      const response = await send(`${options.baseUrl}/api/users/login`, {
        method: "POST",
        headers: { "content-type": "application/json", accept: "application/json" },
        body: JSON.stringify({ user: { email, password } }),
      });
      const body: unknown = await response.json().catch(() => undefined);
      if (!response.ok) {
        throw new Error(messageOf(body));
      }
      const user = (body as { user: { token: string; username: string; email: string } }).user;
      set({ token: user.token, user: { subject: user.username, name: user.username, email: user.email }, expires: expiryOf(user.token) }, false);
    },
  };
}
