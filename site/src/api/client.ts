// The client of the RealWorld surface (/api/*): the kit's createClientFor typed by the pinned specs/api/openapi.yml (src/api/schema.d.ts, `npm run api:generate`), with parseError reading
// the surface's {"errors": {...}} bodies. The token is the one in localStorage["jwtToken"]; the client sends it as "Bearer", which the host accepts beside "Token".
import { ApiError, createClientFor } from "@eolent/api-client";
import type { ClientOf, Problem } from "@eolent/api-client";
import type { components, paths } from "./schema.d.ts";

export type Api = ClientOf<paths, Record<string, never>>;
export type User = components["schemas"]["User"];
export type Profile = components["schemas"]["Profile"];
export type Article = components["schemas"]["Article"];
export type Comment = components["schemas"]["Comment"];

export const apiBase: string = (import.meta.env.VITE_API_URL as string | undefined) ?? "http://localhost:8000/api";
export const tokenKey = "jwtToken";

/** The code of an error read from a RealWorld body; its fields are in `detail` as JSON. */
export const realWorldCode = "RealWorld.Errors";

/** Reads `{"errors": {"field": ["message"]}}` into a problem; anything else is left to the client's default reading. */
export function parseRealWorldError(response: { readonly status: number; readonly text: string }): Problem | undefined {
  try {
    const body = JSON.parse(response.text) as { errors?: unknown };
    if (body !== null && typeof body === "object" && body.errors !== null && typeof body.errors === "object" && !Array.isArray(body.errors)) {
      return { type: "urn:realworld:errors", title: "The request was refused", status: response.status, code: realWorldCode, traceId: "", detail: JSON.stringify(body.errors) } as Problem;
    }
  } catch {
    // not JSON: the default reading
  }
  return undefined;
}

/** The messages to show for a failure: "field message" per entry of a RealWorld body, a sentence for a server error, and "Unable to connect" when the request never got an answer. */
export function messagesOf(error: unknown): string[] {
  if (error instanceof ApiError) {
    if (error.problem.code === realWorldCode && typeof error.problem.detail === "string") {
      try {
        const fields = JSON.parse(error.problem.detail) as Record<string, unknown>;
        const messages = Object.entries(fields).flatMap(([field, value]) => (Array.isArray(value) ? value : [value]).map((m) => `${field} ${String(m)}`));
        if (messages.length > 0) {
          return messages;
        }
      } catch {
        // fall through
      }
    }
    return error.status >= 500 ? ["The server had a problem. Please try again later."] : ["The request could not be completed."];
  }
  return ["Unable to connect to the server. Check your connection and try again."];
}

export function createApi(getToken: () => string | undefined, fetchImpl?: typeof fetch): Api {
  return createClientFor<paths, Record<string, never>>({
    baseUrl: apiBase,
    getToken,
    parseError: parseRealWorldError,
    ...(fetchImpl === undefined ? {} : { fetch: fetchImpl }),
  });
}

export function storedToken(): string | undefined {
  try {
    return window.localStorage.getItem(tokenKey) ?? undefined;
  } catch {
    return undefined;
  }
}

export const api: Api = createApi(storedToken);
