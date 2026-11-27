// The sign-in of the admin: an AuthSession (the kit's contract) over RealWorld's own login, POST /api/users/login. The host issues its own tokens (HS256, a day); there is no identity provider and no
// redirect, so `signIn` and `completeSignIn` do nothing and the sign-in page calls `login(email, password)`. The token lives in sessionStorage, as the kit's OIDC session keeps its tokens: any script that runs in
// the page can read it, so keep injected script out. The session does not renew: when the token expires the person sees "Your session has ended" and signs in again.
import type { AuthSession, AuthUser } from "@eolent/core";

/** The session of the admin: the kit's AuthSession and the password login that fills it. */
export interface ConduitSession extends AuthSession {
  /** Signs in with an e-mail address and a password; rejects with {@link LoginRefused} when the host refuses them. */
  readonly login: (email: string, password: string) => Promise<void>;
}

/** The host refused a login: wrong credentials (401) or a field it does not accept (422). `errors` is the RealWorld error body, `{ "<field>": ["<message>"] }`. */
export class LoginRefused extends Error {
  constructor(
    readonly status: number,
    readonly errors: Readonly<Record<string, readonly string[]>>,
  ) {
    super(`The login was refused (${String(status)}).`);
    this.name = "LoginRefused";
  }
}

interface Stored {
  readonly token: string;
  readonly expiresAt: number;
  readonly user: AuthUser;
}

export interface ConduitSessionOptions {
  /** Where the host is; "" for the same origin (the development server proxies /api). */
  readonly baseUrl?: string;
  readonly storage?: Pick<Storage, "getItem" | "setItem" | "removeItem">;
  readonly fetch?: typeof globalThis.fetch;
  /** The clock, in milliseconds (tests set it). */
  readonly now?: () => number;
}

const key = "realworld.admin.session";

/** The claims of a JWT that the session reads (it does not verify the signature: the host does). */
function claimsOf(token: string): { readonly sub?: unknown; readonly exp?: unknown } {
  const part = token.split(".")[1];
  if (part === undefined) {
    return {};
  }
  try {
    const json = atob(part.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(part.length / 4) * 4, "="));
    const value: unknown = JSON.parse(json);
    return typeof value === "object" && value !== null ? (value as { sub?: unknown; exp?: unknown }) : {};
  } catch {
    return {};
  }
}

function isStored(value: unknown): value is Stored {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const v = value as Partial<Stored>;
  return typeof v.token === "string" && typeof v.expiresAt === "number" && typeof v.user?.subject === "string";
}

/** Creates the session of the admin. */
export function createConduitSession(options: ConduitSessionOptions = {}): ConduitSession {
  const storage = options.storage ?? window.sessionStorage;
  const send = options.fetch ?? ((input: RequestInfo | URL, init?: RequestInit) => globalThis.fetch(input, init));
  const now = options.now ?? Date.now;
  const baseUrl = options.baseUrl ?? "";
  const listeners = new Set<() => void>();
  let ended = false;

  const read = (): Stored | undefined => {
    const text = storage.getItem(key);
    if (text === null) {
      return undefined;
    }
    try {
      const value: unknown = JSON.parse(text);
      return isStored(value) ? value : undefined;
    } catch {
      return undefined;
    }
  };
  // getUser must return the same object while nothing changes (React's useSyncExternalStore compares by reference).
  let current = read();

  const change = (next: Stored | undefined, endedNow: boolean): void => {
    if (next === undefined) {
      storage.removeItem(key);
    } else {
      storage.setItem(key, JSON.stringify(next));
    }
    current = next;
    ended = endedNow;
    for (const listener of [...listeners]) {
      listener();
    }
  };

  const valid = (): Stored | undefined => {
    if (current !== undefined && current.expiresAt <= now()) {
      // Expired and not renewable: the session has ended.
      change(undefined, true);
    }
    return current;
  };

  return {
    getToken: () => Promise.resolve(valid()?.token),
    getUser: () => valid()?.user,
    // No redirect: the sign-in page asks for the e-mail address and the password and calls login.
    signIn: () => Promise.resolve(),
    completeSignIn: () => Promise.resolve(undefined),
    signOut: () => {
      change(undefined, false);
      return Promise.resolve();
    },
    hasEnded: () => ended,
    invalidate: () => {
      change(undefined, true);
      return Promise.resolve();
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    login: async (email, password) => {
      const response = await send(`${baseUrl}/api/users/login`, {
        method: "POST",
        headers: { "content-type": "application/json", accept: "application/json" },
        body: JSON.stringify({ user: { email, password } }),
      });
      const body: unknown = await response.json().catch(() => undefined);
      if (!response.ok) {
        const errors = (body as { errors?: Record<string, string[]> } | undefined)?.errors ?? {};
        throw new LoginRefused(response.status, errors);
      }
      const user = (body as { user?: { token?: unknown; username?: unknown; email?: unknown } } | undefined)?.user;
      if (typeof user?.token !== "string") {
        throw new LoginRefused(response.status, { response: ["is invalid"] });
      }
      const claims = claimsOf(user.token);
      const expiresAt = typeof claims.exp === "number" ? claims.exp * 1000 : now();
      const subject = typeof claims.sub === "string" ? claims.sub : "";
      change(
        {
          token: user.token,
          expiresAt,
          user: {
            subject,
            ...(typeof user.username === "string" ? { name: user.username } : {}),
            ...(typeof user.email === "string" ? { email: user.email } : {}),
          },
        },
        false,
      );
    },
  };
}
