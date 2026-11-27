// The admin's AuthSession over POST /api/users/login.
import { describe, expect, it } from "vitest";
import { LoginRefused, createConduitSession } from "./session.ts";

/** A JWT with these claims (unsigned: the session reads it, the host verifies it). */
function jwt(claims: Record<string, unknown>): string {
  const part = (value: unknown) => btoa(JSON.stringify(value)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
  return `${part({ alg: "HS256", typ: "JWT" })}.${part(claims)}.signature`;
}

function memoryStorage(): Pick<Storage, "getItem" | "setItem" | "removeItem"> & { readonly items: Map<string, string> } {
  const items = new Map<string, string>();
  return {
    items,
    getItem: (k) => items.get(k) ?? null,
    setItem: (k, v) => {
      items.set(k, v);
    },
    removeItem: (k) => {
      items.delete(k);
    },
  };
}

const token = jwt({ sub: "0193a1b2-0000-7000-8000-0000000000a1", tenant_id: "0193a1b2-0000-7000-8000-00000000c0de", exp: 2_000 });

function answering(status: number, body: unknown) {
  const sent: { url: string; init: RequestInit | undefined }[] = [];
  const fetch = (url: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    sent.push({ url: String(url), init });
    return Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } }));
  };
  return { fetch: fetch as typeof globalThis.fetch, sent };
}

describe("the admin's session", () => {
  it("logs in through POST /api/users/login and keeps the token and the user", async () => {
    const storage = memoryStorage();
    const { fetch, sent } = answering(200, { user: { email: "mod@conduit.test", username: "mod", token, bio: null, image: null } });
    const session = createConduitSession({ storage, fetch, now: () => 1_000_000 });
    let changes = 0;
    session.subscribe(() => {
      changes += 1;
    });
    expect(await session.getToken()).toBeUndefined();
    await session.login("mod@conduit.test", "a password");
    expect(sent).toHaveLength(1);
    expect(sent[0]?.url).toBe("/api/users/login");
    expect(sent[0]?.init?.method).toBe("POST");
    expect(JSON.parse(String(sent[0]?.init?.body))).toEqual({ user: { email: "mod@conduit.test", password: "a password" } });
    expect(await session.getToken()).toBe(token);
    expect(session.getUser()).toEqual({ subject: "0193a1b2-0000-7000-8000-0000000000a1", name: "mod", email: "mod@conduit.test" });
    // The same object while nothing changes (useSyncExternalStore).
    expect(session.getUser()).toBe(session.getUser());
    expect(changes).toBe(1);
    // The password is never stored.
    expect([...storage.items.values()].join()).not.toContain("a password");
    // A reload keeps the session.
    expect(await createConduitSession({ storage, fetch, now: () => 1_000_000 }).getToken()).toBe(token);
  });

  it("rejects wrong credentials with LoginRefused and stays signed out", async () => {
    const { fetch } = answering(401, { errors: { credentials: ["invalid"] } });
    const session = createConduitSession({ storage: memoryStorage(), fetch, now: () => 1_000_000 });
    const failure = await session.login("mod@conduit.test", "wrong").catch((e: unknown) => e);
    expect(failure).toBeInstanceOf(LoginRefused);
    expect((failure as LoginRefused).status).toBe(401);
    expect((failure as LoginRefused).errors).toEqual({ credentials: ["invalid"] });
    expect(session.getUser()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(false);
  });

  it("ends when the token expires, and a sign-out is not an ended session", async () => {
    let now = 1_000_000;
    const { fetch } = answering(200, { user: { email: "m@c.test", username: "m", token } });
    const session = createConduitSession({ storage: memoryStorage(), fetch, now: () => now });
    await session.login("m@c.test", "a password");
    now = 2_000_000;
    expect(await session.getToken()).toBeUndefined();
    expect(session.getUser()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(true);
    now = 1_000_000;
    await session.login("m@c.test", "a password");
    expect(session.hasEnded?.()).toBe(false);
    await session.signOut();
    expect(session.getUser()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(false);
  });

  it("drops the token at once when the host refuses it", async () => {
    const { fetch } = answering(200, { user: { email: "m@c.test", username: "m", token } });
    const session = createConduitSession({ storage: memoryStorage(), fetch, now: () => 1_000_000 });
    await session.login("m@c.test", "a password");
    await session.invalidate?.();
    expect(await session.getToken()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(true);
  });
});
