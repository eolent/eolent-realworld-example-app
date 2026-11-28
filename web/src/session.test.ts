import { describe, expect, it } from "vitest";
import { createPasswordSession, expiryOf, messageOf } from "./session.ts";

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

const jwt = (exp: number) => `x.${btoa(JSON.stringify({ sub: "s", exp })).replace(/=+$/, "")}.y`;

describe("the admin's sign-in session", () => {
  it("signs in through POST /api/users/login and keeps the token", async () => {
    const sent: { url: string; body: string }[] = [];
    const token = jwt(4_000_000_000);
    const session = createPasswordSession({
      baseUrl: "",
      storage: new MemoryStorage(),
      fetch: (url, init) => {
        sent.push({ url: String(url), body: String(init?.body) });
        return Promise.resolve(new Response(JSON.stringify({ user: { token, username: "mod", email: "m@x.y", bio: null, image: null } }), { status: 200 }));
      },
    });
    let changes = 0;
    session.subscribe(() => (changes += 1));
    await session.logIn("m@x.y", "secret-pw");
    expect(sent[0]?.url).toBe("/api/users/login");
    expect(JSON.parse(sent[0]?.body ?? "")).toEqual({ user: { email: "m@x.y", password: "secret-pw" } });
    expect(await session.getToken()).toBe(token);
    expect(session.getUser()).toEqual({ subject: "mod", name: "mod", email: "m@x.y" });
    expect(changes).toBe(1);
    await session.signOut();
    expect(await session.getToken()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(false);
  });

  it("shows the RealWorld error of a refused sign-in", async () => {
    const session = createPasswordSession({
      baseUrl: "",
      storage: new MemoryStorage(),
      fetch: () => Promise.resolve(new Response(JSON.stringify({ errors: { credentials: ["invalid"] } }), { status: 401 })),
    });
    await expect(session.logIn("a@b.c", "x")).rejects.toThrow("credentials invalid");
    expect(session.getUser()).toBeUndefined();
  });

  it("ends the session when the token expired or the host refused it", async () => {
    const storage = new MemoryStorage();
    let now = 1_000_000;
    const session = createPasswordSession({
      baseUrl: "",
      storage,
      now: () => now,
      fetch: () => Promise.resolve(new Response(JSON.stringify({ user: { token: jwt(2_000), username: "u", email: "u@x.y" } }), { status: 200 })),
    });
    await session.logIn("u@x.y", "pw");
    expect(await session.getToken()).toBeDefined();
    now = 3_000_000;
    expect(await session.getToken()).toBeUndefined();
    expect(session.hasEnded?.()).toBe(true);
    await session.logIn("u@x.y", "pw");
    await session.invalidate?.();
    expect(session.hasEnded?.()).toBe(true);
    expect(storage.length).toBe(0);
  });

  it("reads the expiry and the error message", () => {
    expect(expiryOf(jwt(10))).toBe(10_000);
    expect(expiryOf("garbage")).toBe(0);
    expect(messageOf({ errors: { email: ["can't be blank"] } })).toBe("email can't be blank");
    expect(messageOf(undefined)).toBe("the sign-in failed");
  });
});
