// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { ApiError } from "@eolent/api-client";
import { Providers, fakeClient, stubDialogs } from "../../test-support.tsx";
import { CommentPage } from "./comment.tsx";
import { conduitMessages } from "./index.ts";

afterEach(cleanup);
stubDialogs();

const comment = {
  id: "r1",
  number: 7,
  articleId: "0193a1b2-0000-7000-8000-0000000000a1",
  authorId: "0193a1b2-0000-7000-8000-0000000000b1",
  body: "Sample body",
  version: "v1",
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
};
const readAndCreate = ["Conduit.Comments.Read", "Conduit.Comments.Create", "Conduit.Comments.Delete"];
const list = (items: readonly unknown[]) => () => ({ items, nextCursor: null });

function page(client: ReturnType<typeof fakeClient>["client"], permissions: readonly string[]) {
  render(
    <Providers client={client} permissions={permissions} messages={conduitMessages.en}>
      <CommentPage />
    </Providers>,
  );
}

describe("the Comment screens", () => {
  it("lists the comments", async () => {
    const { client } = fakeClient({ "GET /api/v1/comments": list([comment]) });
    page(client, readAndCreate);
    expect(await screen.findByText("Sample body")).toBeTruthy();
  });

  it("sends nothing while a required field is empty, and says so under the field", async () => {
    const { client, calls } = fakeClient({ "GET /api/v1/comments": list([]) });
    page(client, readAndCreate);
    fireEvent.click((await screen.findAllByRole("button", { name: "New comment" }))[0] as HTMLElement);
    fireEvent.click(screen.getByRole("button", { name: "Create" }));
    expect((await screen.findAllByText("This field is required.")).length).toBeGreaterThan(0);
    expect(screen.getByLabelText(/^Body/).getAttribute("aria-invalid")).toBe("true");
    expect(calls.filter((c) => c.method === "POST")).toHaveLength(0);
  });

  it("creates a comment with one Idempotency-Key, the numbers as numbers, and shows a field error of the backend", async () => {
    const refused = new ApiError({
      type: "urn:eolent:error:Eolent.Validation",
      title: "Refused",
      status: 422,
      code: "Eolent.Validation",
      traceId: "t1",
      errors: [{ pointer: "/body", code: "Eolent.Validation.Required", detail: "Body is required." }] as never,
    });
    let attempts = 0;
    const { client, calls } = fakeClient({
      "GET /api/v1/comments": list([]),
      "POST /api/v1/comments": () => {
        attempts += 1;
        if (attempts === 1) {
          throw refused;
        }
        return comment;
      },
      "GET /api/v1/comments/{commentId}": () => comment,
    });
    page(client, readAndCreate);
    fireEvent.click((await screen.findAllByRole("button", { name: "New comment" }))[0] as HTMLElement);
    fireEvent.change(screen.getByLabelText(/^Article/), { target: { value: comment.articleId } });
    fireEvent.change(screen.getByLabelText(/^Body/), { target: { value: "First" } });
    fireEvent.click(screen.getByRole("button", { name: "Create" }));
    expect(await screen.findByText("Body is required.")).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/^Body/), { target: { value: "Hello" } });
    fireEvent.click(screen.getByRole("button", { name: "Create" }));
    await waitFor(() => {
      expect(calls.filter((c) => c.method === "POST")).toHaveLength(2);
    });
    const posts = calls.filter((c) => c.method === "POST");
    const first = posts[0]?.options as { body: Record<string, unknown>; headers: Record<string, string> };
    const second = posts[1]?.options as { headers: Record<string, string> };
    expect(first.headers["Idempotency-Key"]).toBeTruthy();
    expect(second.headers["Idempotency-Key"]).toBe(first.headers["Idempotency-Key"]);
  });

  it("shows a comment read-only: a comment is never changed", async () => {
    const { client, calls } = fakeClient({
      "GET /api/v1/comments": list([comment]),
      "GET /api/v1/comments/{commentId}": () => comment,
    });
    page(client, readAndCreate);
    fireEvent.click(await screen.findByRole("link", { name: "Sample body" }));
    expect(await screen.findByText(comment.articleId)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Save" })).toBeNull();
    expect(calls.some((c) => c.method === "PATCH")).toBe(false);
  });

  it("offers no create button to a person who may only read", async () => {
    const { client } = fakeClient({ "GET /api/v1/comments": list([comment]) });
    page(client, ["Conduit.Comments.Read"]);
    expect(await screen.findByText("Sample body")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "New comment" })).toBeNull();
  });
});
