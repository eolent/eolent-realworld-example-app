// @vitest-environment jsdom
// The remove action of the admin is gated by the Moderate permissions (never by Delete), and the screens by the native API's read permissions (GET /api/v1/me/access).
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { createAccess } from "@eolent/core";
import { Providers, fakeClient, stubDialogs } from "../../test-support.tsx";
import { registry } from "../index.ts";
import { ArticlePage } from "./article.tsx";
import { CommentPage } from "./comment.tsx";
import { conduitMessages } from "./index.ts";

afterEach(cleanup);
stubDialogs();

// The two sets of the host's grant store (ConduitPermissions.Member and .Moderator in RealWorld.Conduit.Application).
const member = [
  "Conduit.Articles.Create",
  "Conduit.Articles.Delete",
  "Conduit.Articles.Read",
  "Conduit.Articles.Update",
  "Conduit.Comments.Create",
  "Conduit.Comments.Delete",
  "Conduit.Comments.Read",
];
const moderator = [
  ...member,
  "Conduit.Articles.Moderate",
  "Conduit.Comments.Moderate",
  "Conduit.Accounts.Read",
  "Conduit.Accounts.Update",
  "Conduit.Accounts.SetModerator",
];

const me = "0193a1b2-0000-7000-8000-0000000000a1";
const someoneElse = "0193a1b2-0000-7000-8000-0000000000a2";
const article = (id: string, title: string, authorId: string) => ({
  id,
  slug: `${id}-slug`,
  title,
  description: "A description",
  tagList: [],
  authorId,
  version: `v-${id}`,
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
});
const comment = (id: string, body: string, authorId: string) => ({
  id,
  number: 1,
  articleId: "a1",
  authorId,
  body,
  version: `v-${id}`,
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
});
const list = (items: readonly unknown[]) => () => ({ items, nextCursor: null });
const removeButtons = () => screen.queryAllByRole("button", { name: /^Remove/ });

function show(page: "articles" | "comments", client: ReturnType<typeof fakeClient>["client"], permissions: readonly string[]) {
  render(
    <Providers client={client} permissions={permissions} messages={conduitMessages.en}>
      {page === "articles" ? <ArticlePage /> : <CommentPage />}
    </Providers>,
  );
}

describe("the remove action", () => {
  it("is not shown to a member, not even on its own article (a member holds Delete, not Moderate)", async () => {
    const own = article("a1", "My own article", me);
    const { client } = fakeClient({
      "GET /api/v1/articles": list([own]),
      "GET /api/v1/articles/{articleId}": () => own,
    });
    show("articles", client, member);
    expect(await screen.findByText("My own article")).toBeTruthy();
    expect(removeButtons()).toHaveLength(0);
    // Nor in the detail of the article.
    fireEvent.click(screen.getByRole("link", { name: "My own article" }));
    expect(await screen.findByRole("heading", { name: "My own article" })).toBeTruthy();
    expect(removeButtons()).toHaveLength(0);
  });

  it("is not shown to a member on its own comment", async () => {
    const { client } = fakeClient({ "GET /api/v1/comments": list([comment("c1", "My own comment", me)]) });
    show("comments", client, member);
    expect(await screen.findByText("My own comment")).toBeTruthy();
    expect(removeButtons()).toHaveLength(0);
  });

  it("is shown to a moderator on every article, whoever wrote it, and removes with If-Match", async () => {
    const { client, calls } = fakeClient({
      "GET /api/v1/articles": list([article("a1", "Mine", me), article("a2", "Theirs", someoneElse)]),
      "DELETE /api/v1/articles/{articleId}": () => undefined,
    });
    show("articles", client, moderator);
    expect(await screen.findByText("Theirs")).toBeTruthy();
    const rows = screen.getAllByRole("row").slice(1);
    expect(rows).toHaveLength(2);
    for (const row of rows) {
      expect(within(row).getAllByRole("button", { name: /^Remove/ })).toHaveLength(1);
    }
    fireEvent.click(screen.getByRole("button", { name: "Remove: Theirs" }));
    const dialog = await screen.findByRole("dialog", { name: "Remove this article?" });
    fireEvent.click(within(dialog).getByRole("button", { name: "Remove" }));
    await waitFor(() => {
      expect(calls.some((c) => c.method === "DELETE")).toBe(true);
    });
    const remove = calls.find((c) => c.method === "DELETE")?.options as { path: Record<string, string>; headers: Record<string, string> };
    expect(remove.path).toEqual({ articleId: "a2" });
    expect(remove.headers["If-Match"]).toBe('"v-a2"');
  });

  it("is shown to a moderator on every comment, whoever wrote it", async () => {
    const { client, calls } = fakeClient({
      "GET /api/v1/comments": list([comment("c1", "Mine", me), comment("c2", "Theirs", someoneElse)]),
      "DELETE /api/v1/comments/{commentId}": () => undefined,
    });
    show("comments", client, moderator);
    expect(await screen.findByText("Theirs")).toBeTruthy();
    const rows = screen.getAllByRole("row").slice(1);
    expect(rows).toHaveLength(2);
    for (const row of rows) {
      expect(within(row).getAllByRole("button", { name: /^Remove/ })).toHaveLength(1);
    }
    fireEvent.click(screen.getByRole("button", { name: "Remove: Mine" }));
    fireEvent.click(within(await screen.findByRole("dialog", { name: "Remove this comment?" })).getByRole("button", { name: "Remove" }));
    await waitFor(() => {
      expect(calls.some((c) => c.method === "DELETE")).toBe(true);
    });
    const remove = calls.find((c) => c.method === "DELETE")?.options as { path: Record<string, string>; headers: Record<string, string> };
    expect(remove.path).toEqual({ commentId: "c1" });
    expect(remove.headers["If-Match"]).toBe('"v-c1"');
  });

  it("follows Moderate alone: Delete without Moderate shows none, Moderate shows one", async () => {
    const { client } = fakeClient({ "GET /api/v1/articles": list([article("a1", "Any", someoneElse)]) });
    show("articles", client, ["Conduit.Articles.Read", "Conduit.Articles.Delete"]);
    expect(await screen.findByText("Any")).toBeTruthy();
    expect(removeButtons()).toHaveLength(0);
    cleanup();
    show("articles", client, ["Conduit.Articles.Read", "Conduit.Articles.Moderate"]);
    expect(await screen.findByText("Any")).toBeTruthy();
    expect(removeButtons()).toHaveLength(1);
  });
});

describe("the screens a caller sees", () => {
  const access = (permissions: readonly string[]) =>
    createAccess({ tenantId: "0193a1b2-0000-7000-8000-00000000c0de", permissions: [...permissions], features: {} });

  it("a member has no Account screen, in the menu or as a route, and has the Article and Comment screens", () => {
    const routes = registry.routes(access(member)).map((r) => r.path);
    const menu = registry.menu(access(member)).map((m) => m.route);
    expect(routes.some((p) => p.startsWith("/accounts"))).toBe(false);
    expect(menu).not.toContain("conduit.accounts");
    expect(routes).toEqual(expect.arrayContaining(["/articles", "/articles/:id", "/comments", "/comments/:id"]));
    expect(menu).toEqual(expect.arrayContaining(["conduit.articles", "conduit.comments"]));
  });

  it("a moderator has the Account screen", () => {
    expect(registry.routes(access(moderator)).map((r) => r.path)).toEqual(expect.arrayContaining(["/accounts", "/accounts/:id"]));
    expect(registry.menu(access(moderator)).map((m) => m.route)).toContain("conduit.accounts");
  });

  it("a caller without permissions has no screen at all", () => {
    expect(registry.routes(access([]))).toHaveLength(0);
    expect(registry.menu(access([]))).toHaveLength(0);
  });
});
