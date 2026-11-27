// The client of the RealWorld surface (/api/*): the kit's createClientFor, typed by the pinned specs/api/openapi.yml (src/generated/schema.d.ts), with a parseError that reads the surface's
// {"errors": {"<field>": ["<message>"]}} bodies. The kit's client sends `Authorization: Bearer <jwt>`, which the host accepts as it accepts `Token <jwt>`.
import { ApiError, createClientFor, type ClientOf, type Problem } from "@eolent/api-client";
import type { components, paths } from "./generated/schema";

export type User = components["schemas"]["User"];
export type Profile = components["schemas"]["Profile"];
export type Article = components["schemas"]["Article"];
export type ArticleItem = Omit<Article, "body">;
export type Comment = components["schemas"]["Comment"];

/** The RealWorld paths have no Eolent list filters. */
type NoFilters = Record<string, never>;
export type ConduitClient = ClientOf<paths, NoFilters>;

/** The field errors of a RealWorld error body, carried in the problem the client throws. */
export type FieldErrors = Readonly<Record<string, readonly string[]>>;

/** The problem the site makes of a RealWorld error body: the kit's Problem plus the field errors. */
export interface RealWorldProblem extends Problem {
  readonly fieldErrors: FieldErrors;
}

/**
 * The client's `parseError`: reads `{"errors": {...}}` (every error of the surface, and those that the mocks of the Playwright suite send) into a problem with the field errors. Anything else (an empty body, HTML,
 * an Eolent problem) is declined, so the client's own reading applies.
 */
export function parseRealWorldError(response: { readonly status: number; readonly text: string }): RealWorldProblem | undefined {
  let value: unknown;
  try {
    value = JSON.parse(response.text);
  } catch {
    return undefined;
  }
  if (typeof value !== "object" || value === null || !("errors" in value)) {
    return undefined;
  }
  const errors: unknown = (value as { errors: unknown }).errors;
  if (typeof errors !== "object" || errors === null || Array.isArray(errors)) {
    return undefined;
  }
  const fieldErrors: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(errors)) {
    const list = (Array.isArray(messages) ? messages : [messages]).filter((m): m is string => typeof m === "string" && m.length > 0);
    if (list.length > 0) {
      fieldErrors[field] = list;
    }
  }
  return {
    type: "urn:realworld:error",
    title: "The RealWorld API refused the request",
    status: response.status,
    code: `RealWorld.${String(response.status)}`,
    traceId: "",
    fieldErrors,
  };
}

/** The text shown when the API cannot be reached at all. */
export const unreachableMessage = "Unable to connect to the server. Check your connection and try again.";

function isRealWorldProblem(problem: Problem): problem is RealWorldProblem {
  return typeof (problem as Partial<RealWorldProblem>).fieldErrors === "object";
}

/** True when the call never got an HTTP answer (the network failed, the browser aborted it): fetch rejects with something that is not the client's ApiError. */
export function isUnreachable(error: unknown): boolean {
  return !(error instanceof ApiError) && !(error instanceof UnexpectedAnswer);
}

/** The lines of an error list for an error of a call: the field errors of the body ("email is invalid"), or a sentence for a failure without them. Never HTML: the lines are rendered as text. */
export function errorMessages(error: unknown): string[] {
  if (error instanceof UnexpectedAnswer) {
    return [error.message];
  }
  if (!(error instanceof ApiError)) {
    return [unreachableMessage];
  }
  const problem = error.problem;
  if (isRealWorldProblem(problem)) {
    const lines = Object.entries(problem.fieldErrors).flatMap(([field, messages]) => messages.map((m) => (field === "message" ? m : `${field} ${m}`)));
    if (lines.length > 0) {
      return lines;
    }
  }
  if (error.status === 401) {
    return ["You need to sign in again."];
  }
  if (error.status === 403) {
    return ["You are not allowed to do that."];
  }
  if (error.status === 404) {
    return ["It was not found."];
  }
  if (error.status >= 500) {
    return ["The server could not handle the request. Try again later."];
  }
  if (error.status < 300) {
    return ["The server sent an answer the site cannot read."];
  }
  return [`The request was refused (${String(error.status)}).`];
}

export interface ClientSettings {
  readonly baseUrl: string;
  /** The token to send: only while the session holds a confirmed user. */
  readonly getToken: () => string | undefined;
  readonly fetch?: typeof fetch;
}

/** Creates the client of the RealWorld surface. */
export function createConduitClient(settings: ClientSettings): ConduitClient {
  return createClientFor<paths, NoFilters>({
    baseUrl: settings.baseUrl,
    getToken: settings.getToken,
    parseError: parseRealWorldError,
    ...(settings.fetch ? { fetch: settings.fetch } : {}),
  });
}

/** True for a value of the shape of a User (the empty or odd body of a broken server is not one). */
export function isUser(value: unknown): value is User {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const v = value as Partial<User>;
  return typeof v.username === "string" && typeof v.email === "string" && typeof v.token === "string";
}

/** The articles and their count of a list answer, or an error when the answer has another shape (an empty 204, say). */
export function articlesOf(value: unknown): { readonly articles: ArticleItem[]; readonly articlesCount: number } {
  if (typeof value === "object" && value !== null) {
    const v = value as { articles?: unknown; articlesCount?: unknown };
    if (Array.isArray(v.articles) && typeof v.articlesCount === "number") {
      return { articles: v.articles as ArticleItem[], articlesCount: v.articlesCount };
    }
  }
  throw new UnexpectedAnswer();
}

/** The answer of the server had a shape the site cannot use. */
export class UnexpectedAnswer extends Error {
  constructor() {
    super("The server sent an answer the site cannot read.");
    this.name = "UnexpectedAnswer";
  }
}
