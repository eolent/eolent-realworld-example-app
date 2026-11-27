// Helpers of the site's tests: a fake fetch that answers by method and path, and an in-memory Storage.

export type Answer = { readonly status: number; readonly body?: unknown; readonly raw?: string } | Error;

export interface FakeFetch {
  readonly fetch: typeof fetch;
  readonly calls: { method: string; url: string; headers: Record<string, string>; body: string | undefined }[];
}

/** A fetch that answers `METHOD /path` (the path after /api, without the query) from the table; an Error rejects like a network failure; an unknown route is a 404. */
export function fakeFetch(table: Record<string, Answer | (() => Answer)>): FakeFetch {
  const calls: FakeFetch["calls"] = [];
  const fetchFn = (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = String(input);
    const method = init?.method ?? "GET";
    calls.push({ method, url, headers: { ...(init?.headers as Record<string, string>) }, body: typeof init?.body === "string" ? init.body : undefined });
    const path = new URL(url).pathname.replace(/^\/api/, "");
    const entry = table[`${method} ${path}`];
    const answer = typeof entry === "function" ? entry() : (entry ?? { status: 404, body: { errors: { resource: ["not found"] } } });
    if (answer instanceof Error) {
      return Promise.reject(answer);
    }
    const text = answer.raw ?? (answer.body === undefined ? "" : JSON.stringify(answer.body));
    return Promise.resolve(new Response(answer.status === 204 ? null : text, { status: answer.status, headers: { "content-type": "application/json" } }));
  };
  return { fetch: fetchFn as typeof fetch, calls };
}

export function memoryStorage(initial: Record<string, string> = {}): Storage {
  const values = new Map(Object.entries(initial));
  return {
    get length() {
      return values.size;
    },
    clear: () => values.clear(),
    getItem: (key) => values.get(key) ?? null,
    key: (index) => [...values.keys()][index] ?? null,
    removeItem: (key) => {
      values.delete(key);
    },
    setItem: (key, value) => {
      values.set(key, value);
    },
  };
}

export const aUser = { username: "jane", email: "jane@example.com", bio: null, image: null, token: "fresh-token" };
