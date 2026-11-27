import { ApiError } from "@eolent/api-client";
import { describe, expect, it } from "vitest";
import { articlesOf, createConduitClient, errorMessages, parseRealWorldError, unreachableMessage, UnexpectedAnswer } from "./api";
import { fakeFetch } from "./test-support";

describe("parseRealWorldError", () => {
  it("reads the field errors of a RealWorld body", () => {
    const problem = parseRealWorldError({ status: 422, text: JSON.stringify({ errors: { email: ["is invalid"], username: ["can't be blank", "has already been taken"] } }) });
    expect(problem?.status).toBe(422);
    expect(problem?.fieldErrors).toEqual({ email: ["is invalid"], username: ["can't be blank", "has already been taken"] });
  });

  it("declines what is not a RealWorld body", () => {
    expect(parseRealWorldError({ status: 500, text: "" })).toBeUndefined();
    expect(parseRealWorldError({ status: 502, text: "<html>Bad gateway</html>" })).toBeUndefined();
    expect(parseRealWorldError({ status: 400, text: JSON.stringify({ code: "Eolent.Validation", title: "x" }) })).toBeUndefined();
    expect(parseRealWorldError({ status: 400, text: JSON.stringify({ errors: ["a list"] }) })).toBeUndefined();
  });
});

describe("errorMessages", () => {
  it("joins the field and the message, and leaves a bare message alone", () => {
    const client = createConduitClient({
      baseUrl: "http://api.test/api",
      getToken: () => undefined,
      fetch: fakeFetch({ "POST /users/login": { status: 401, body: { errors: { credentials: ["invalid"], message: ["Session expired"] } } } }).fetch,
    });
    return client.post("/users/login", { body: { user: { email: "a@b.c", password: "x" } } }).then(
      () => expect.unreachable(),
      (error: unknown) => {
        expect(error).toBeInstanceOf(ApiError);
        expect(errorMessages(error)).toEqual(["credentials invalid", "Session expired"]);
      },
    );
  });

  it("says the server cannot be reached for a network failure", () => {
    expect(errorMessages(new TypeError("Failed to fetch"))).toEqual([unreachableMessage]);
    expect(unreachableMessage).toContain("Unable to connect");
  });

  it("has a sentence for an error without field errors", async () => {
    const client = createConduitClient({ baseUrl: "http://api.test/api", getToken: () => undefined, fetch: fakeFetch({ "GET /tags": { status: 500, raw: "oops" } }).fetch });
    const error: unknown = await client.get("/tags").catch((e: unknown) => e);
    expect(errorMessages(error)).toEqual(["The server could not handle the request. Try again later."]);
  });

  it("reports an unreadable answer as such, not as a lost connection", () => {
    expect(errorMessages(new UnexpectedAnswer())).toEqual(["The server sent an answer the site cannot read."]);
  });
});

describe("the client", () => {
  it("sends the token it is given, and none without one", async () => {
    let token: string | undefined;
    const fake = fakeFetch({ "GET /tags": { status: 200, body: { tags: [] } } });
    const client = createConduitClient({ baseUrl: "http://api.test/api", getToken: () => token, fetch: fake.fetch });
    await client.get("/tags");
    token = "abc";
    await client.get("/tags");
    expect(fake.calls[0]?.headers.authorization).toBeUndefined();
    expect(fake.calls[1]?.headers.authorization).toBe("Bearer abc");
    expect(fake.calls[1]?.url).toBe("http://api.test/api/tags");
  });
});

describe("articlesOf", () => {
  it("accepts a list answer and refuses an empty or odd one", () => {
    expect(articlesOf({ articles: [], articlesCount: 0 })).toEqual({ articles: [], articlesCount: 0 });
    expect(() => articlesOf(undefined)).toThrow(UnexpectedAnswer);
    expect(() => articlesOf({ articles: "x" })).toThrow(UnexpectedAnswer);
  });
});
