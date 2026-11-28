import { describe, expect, it } from "vitest";
import { ApiError } from "@eolent/api-client";
import type { Problem } from "@eolent/api-client";
import { createApi, messagesOf, parseRealWorldError, tokenKey } from "./api/client.ts";
import { createAuth, debugInterface, rejectsToken } from "./auth.ts";
import { redirectOf } from "./pages/account.tsx";

class MemoryStorage implements Storage {
  private readonly items = new Map<string, string>();
  get length(): number {
    return this.items.size;
  }
  clear(): void {
    this.items.clear();
  }
  getItem(key: string): string | null {
    return this.items.get(key) ?? null;
  }
  key(index: number): string | null {
    return [...this.items.keys()][index] ?? null;
  }
  removeItem(key: string): void {
    this.items.delete(key);
  }
  setItem(key: string, value: string): void {
    this.items.set(key, value);
  }
}

const user = { username: "jane", email: "jane@example.com", bio: null, image: null, token: "new-token" };

/** An auth over a fake API whose GET /api/user answers with the given response (or throws). */
function setup(answer: () => Response) {
  const storage = new MemoryStorage();
  storage.setItem(tokenKey, "old-token");
  const sent: string[] = [];
  const api = createApi(
    () => storage.getItem(tokenKey) ?? undefined,
    (input, init) => {
      sent.push(`${String(init?.method)} ${String(input)} ${String((init?.headers as Record<string, string>).authorization)}`);
      return Promise.resolve(answer());
    },
  );
  return { storage, auth: createAuth(api, storage), sent };
}

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });

describe("the start of a session", () => {
  it("is anonymous without a token and asks nothing", async () => {
    const storage = new MemoryStorage();
    const auth = createAuth(createApi(() => undefined, () => Promise.reject(new Error("no call expected"))), storage);
    expect(auth.snapshot().status).toBe("unauthenticated");
    await auth.start();
    expect(auth.snapshot().status).toBe("unauthenticated");
  });

  it("signs the user in with the token and keeps the token the API returns", async () => {
    const { auth, storage, sent } = setup(() => json(200, { user }));
    expect(auth.snapshot().status).toBe("loading");
    await auth.start();
    expect(sent[0]).toContain("GET");
    expect(sent[0]).toContain("/user Bearer old-token");
    expect(auth.snapshot()).toEqual({ status: "authenticated", user });
    expect(storage.getItem(tokenKey)).toBe("new-token");
  });

  it.each([400, 401, 403, 404])("drops the token on %i", async (status) => {
    const { auth, storage } = setup(() => json(status, { errors: { token: ["is invalid"] } }));
    await auth.start();
    expect(auth.snapshot().status).toBe("unauthenticated");
    expect(storage.getItem(tokenKey)).toBeNull();
  });

  it.each([
    ["a 500", () => json(500, { errors: { server: ["down"] } })],
    ["malformed JSON", () => new Response("{ not json", { status: 200 })],
    ["an empty body", () => new Response("", { status: 200 })],
  ])("keeps the token and is unavailable on %s", async (_name, answer) => {
    const { auth, storage } = setup(answer);
    await auth.start();
    expect(auth.snapshot().status).toBe("unavailable");
    expect(storage.getItem(tokenKey)).toBe("old-token");
  });

  it("is unavailable when the network fails", async () => {
    const storage = new MemoryStorage();
    storage.setItem(tokenKey, "t");
    const auth = createAuth(createApi(() => "t", () => Promise.reject(new TypeError("Failed to fetch"))), storage);
    await auth.start();
    expect(auth.snapshot().status).toBe("unavailable");
    expect(rejectsToken(new TypeError("x"))).toBe(false);
  });

  it("exposes the debug interface of the selectors contract", async () => {
    const { auth, storage } = setup(() => json(200, { user }));
    const debug = debugInterface(auth, storage);
    expect(debug.getAuthState()).toBe("loading");
    await auth.start();
    expect(debug.getToken()).toBe("new-token");
    expect(debug.getCurrentUser()).toEqual({ ...user, token: "new-token" });
    await auth.signOut();
    expect(debug.getToken()).toBeNull();
    expect(debug.getAuthState()).toBe("unauthenticated");
    expect(debug.getCurrentUser()).toBeNull();
  });
});

describe("the errors of the RealWorld surface", () => {
  it("reads {errors} bodies into field messages", () => {
    const problem = parseRealWorldError({ status: 422, text: JSON.stringify({ errors: { email: ["can't be blank", "is invalid"], username: ["has already been taken"] } }) });
    expect(messagesOf(new ApiError(problem as Problem))).toEqual(["email can't be blank", "email is invalid", "username has already been taken"]);
  });

  it("declines what it does not recognise", () => {
    expect(parseRealWorldError({ status: 502, text: "<html>bad gateway</html>" })).toBeUndefined();
    expect(parseRealWorldError({ status: 500, text: JSON.stringify({ errors: ["x"] }) })).toBeUndefined();
  });

  it("says Unable to connect when there was no answer, and something sensible for a server error", () => {
    expect(messagesOf(new TypeError("Failed to fetch"))[0]).toContain("Unable to connect");
    const problem = { type: "x", title: "t", status: 500, code: "Eolent.Unexpected", traceId: "" } as Problem;
    expect(messagesOf(new ApiError(problem))[0]).toContain("server");
  });

  it("returns to a path of this site after signing in, and nowhere else", () => {
    expect(redirectOf("?redirect=%2Farticle%2Fx")).toBe("/article/x");
    expect(redirectOf("?redirect=https%3A%2F%2Fevil.example")).toBe("/");
    expect(redirectOf("?redirect=%2F%2Fevil.example")).toBe("/");
    expect(redirectOf("")).toBe("/");
  });
});
