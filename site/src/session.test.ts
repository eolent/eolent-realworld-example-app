import { describe, expect, it } from "vitest";
import { createSiteSession, debugInterface, tokenKey } from "./session";
import { aUser, fakeFetch, memoryStorage, type Answer } from "./test-support";

const base = "http://api.test/api";

function started(answer: Answer, token: string | null = "stored-token") {
  const storage = memoryStorage(token ? { [tokenKey]: token } : {});
  const fake = fakeFetch({ "GET /user": answer });
  const session = createSiteSession({ baseUrl: base, storage, fetch: fake.fetch });
  return { session, storage, fake, done: session.start() };
}

describe("the session at start", () => {
  it("is unauthenticated without a token and asks nothing", async () => {
    const { session, fake, done } = started({ status: 200, body: { user: aUser } }, null);
    await done;
    expect(session.snapshot().state).toBe("unauthenticated");
    expect(fake.calls).toHaveLength(0);
  });

  it("is loading until the user is read, and sends the stored token as `Token`", async () => {
    const { session, fake, done } = started({ status: 200, body: { user: aUser } });
    expect(session.snapshot().state).toBe("loading");
    await done;
    expect(fake.calls[0]?.headers.authorization).toBe("Token stored-token");
  });

  it("is authenticated with the user, and keeps the fresh token the host sends", async () => {
    const { session, storage, done } = started({ status: 200, body: { user: aUser } });
    await done;
    expect(session.snapshot()).toEqual({ state: "authenticated", user: aUser });
    expect(storage.getItem(tokenKey)).toBe("fresh-token");
    expect(session.getUser()).toEqual({ subject: "jane", name: "jane", email: "jane@example.com" });
  });

  it.each([400, 401, 403, 404])("drops the token on a %i", async (status) => {
    const { session, storage, done } = started({ status, body: { errors: { token: ["is invalid"] } } });
    await done;
    expect(session.snapshot().state).toBe("unauthenticated");
    expect(storage.getItem(tokenKey)).toBeNull();
    expect(session.hasEnded?.()).toBe(true);
  });

  it.each<[string, Answer]>([
    ["a 500", { status: 500, body: { errors: { server: ["down"] } } }],
    ["a 503 without a body", { status: 503 }],
    ["a network failure", new TypeError("Failed to fetch")],
    ["malformed JSON", { status: 200, raw: "{ not json }}" }],
    ["an empty 200", { status: 200, raw: "" }],
    ["a 200 that is not a user", { status: 200, body: { user: { username: "x" } } }],
  ])("is unavailable and keeps the token on %s", async (_name, answer) => {
    const { session, storage, done } = started(answer);
    await done;
    expect(session.snapshot().state).toBe("unavailable");
    expect(storage.getItem(tokenKey)).toBe("stored-token");
  });
});

describe("signing in and out", () => {
  it("stores the token of a login and never the password", async () => {
    const storage = memoryStorage();
    const fake = fakeFetch({ "POST /users/login": { status: 200, body: { user: aUser } } });
    const session = createSiteSession({ baseUrl: base, storage, fetch: fake.fetch });
    await session.login("jane@example.com", "secret-password");
    expect(session.snapshot().state).toBe("authenticated");
    expect(storage.getItem(tokenKey)).toBe("fresh-token");
    expect(storage.length).toBe(1);
    expect(JSON.stringify([...Array(storage.length).keys()].map((i) => storage.getItem(storage.key(i) ?? "")))).not.toContain("secret-password");
  });

  it("leaves the session as it was when the login is refused", async () => {
    const storage = memoryStorage();
    const fake = fakeFetch({ "POST /users/login": { status: 401, body: { errors: { credentials: ["invalid"] } } } });
    const session = createSiteSession({ baseUrl: base, storage, fetch: fake.fetch });
    await expect(session.login("jane@example.com", "wrong")).rejects.toThrow();
    expect(session.snapshot().state).toBe("unauthenticated");
    expect(storage.getItem(tokenKey)).toBeNull();
  });

  it("registers, and the client then sends the token", async () => {
    const storage = memoryStorage();
    const fake = fakeFetch({ "POST /users": { status: 201, body: { user: aUser } }, "GET /tags": { status: 200, body: { tags: [] } } });
    const session = createSiteSession({ baseUrl: base, storage, fetch: fake.fetch });
    await session.register("jane", "jane@example.com", "password123");
    await session.client.get("/tags");
    expect(fake.calls[1]?.headers.authorization).toBe("Bearer fresh-token");
  });

  it("sends no token while the user is unconfirmed (unavailable)", async () => {
    const { session, fake, done } = started({ status: 500 });
    await done;
    await session.client.get("/tags").catch(() => undefined);
    expect(fake.calls[1]?.headers.authorization).toBeUndefined();
  });

  it("signs out: the token is gone and the session did not end by itself", async () => {
    const { session, storage, done } = started({ status: 200, body: { user: aUser } });
    await done;
    await session.signOut();
    expect(storage.getItem(tokenKey)).toBeNull();
    expect(session.snapshot()).toEqual({ state: "unauthenticated", user: null });
    expect(session.hasEnded?.()).toBe(false);
  });

  it("lets a login that happens while the user is read win", async () => {
    const storage = memoryStorage({ [tokenKey]: "old" });
    let release: (() => void) | undefined;
    const slow = new Promise<void>((resolve) => (release = resolve));
    const fake = fakeFetch({ "POST /users/login": { status: 200, body: { user: aUser } } });
    const session = createSiteSession({
      baseUrl: base,
      storage,
      fetch: (input, init) => (String(input).endsWith("/user") ? slow.then(() => new Response("", { status: 401 })) : fake.fetch(input, init)),
    });
    const starting = session.start();
    await session.login("jane@example.com", "pw");
    release?.();
    await starting;
    expect(session.snapshot().state).toBe("authenticated");
    expect(storage.getItem(tokenKey)).toBe("fresh-token");
  });

  it("notifies subscribers", async () => {
    const { session, done } = started({ status: 200, body: { user: aUser } });
    const seen: string[] = [];
    session.subscribe(() => seen.push(session.snapshot().state));
    await done;
    await session.signOut();
    expect(seen).toEqual(["authenticated", "unauthenticated"]);
  });
});

describe("the debug interface", () => {
  it("reports the token, the state and the user", async () => {
    const { session, done } = started({ status: 200, body: { user: aUser } });
    const debug = debugInterface(session);
    expect(debug.getAuthState()).toBe("loading");
    await done;
    expect(debug.getToken()).toBe("fresh-token");
    expect(debug.getAuthState()).toBe("authenticated");
    expect(debug.getCurrentUser()).toEqual(aUser);
  });
});
