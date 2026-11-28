// @vitest-environment jsdom
// The admin's moderation: the remove action is gated by Moderate, never by Delete, and the Account screens by Conduit.Accounts.Read.
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { createAccess } from "@eolent/core";
import { Providers, fakeClient, stubDialogs } from "../../test-support.tsx";
import { registry } from "../index.ts";
import { ArticlePage } from "./article.tsx";
import { CommentPage } from "./comment.tsx";
import { conduitMessages } from "./index.ts";

afterEach(cleanup);
stubDialogs();

// What the grant store of the host hands out (ConduitPermissions): a member holds Delete for its own rows; a moderator holds the member set and the moderator rows.
const member = [
  "Conduit.Articles.Read",
  "Conduit.Articles.Create",
  "Conduit.Articles.Update",
  "Conduit.Articles.Delete",
  "Conduit.Comments.Read",
  "Conduit.Comments.Create",
  "Conduit.Comments.Delete",
];
const moderator = [
  ...member,
  "Conduit.Articles.Moderate",
  "Conduit.Comments.Moderate",
  "Conduit.Accounts.Read",
  "Conduit.Accounts.Update",
  "Conduit.Accounts.SetModerator",
  "Audit.AuditLogs.Read",
];
const me = "11111111-1111-7111-8111-111111111111";
const someone = "22222222-2222-7222-8222-222222222222";
const article = (id: string, title: string, authorId: string) => ({
  id,
  slug: title.toLowerCase(),
  title,
  description: "d",
  body: "b",
  authorId,
  version: "v1",
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
});
const comment = (id: string, body: string, authorId: string) => ({
  id,
  articleId: "a1",
  authorId,
  body,
  version: "v1",
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
});
const list = (items: readonly unknown[]) => () => ({ items, nextCursor: null });

describe("the remove action of the admin", () => {
  it("is not offered to a member, not even on its own article", async () => {
    const { client } = fakeClient({ "GET /api/v1/articles": list([article("a1", "Mine", me)]) });
    render(
      <Providers client={client} permissions={member} messages={conduitMessages.en}>
        <ArticlePage />
      </Providers>,
    );
    expect(await screen.findByText("Mine")).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Remove/ })).toBeNull();
  });

  it("is not offered to a member on its own comment", async () => {
    const { client } = fakeClient({ "GET /api/v1/comments": list([comment("c1", "My comment", me)]) });
    render(
      <Providers client={client} permissions={member} messages={conduitMessages.en}>
        <CommentPage />
      </Providers>,
    );
    expect(await screen.findByText("My comment")).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Remove/ })).toBeNull();
  });

  it("is offered to a moderator on every article, and removes through the native DELETE", async () => {
    const { client, calls } = fakeClient({
      "GET /api/v1/articles": list([article("a1", "Mine", me), article("a2", "Theirs", someone)]),
      "DELETE /api/v1/articles/{articleId}": () => undefined,
    });
    render(
      <Providers client={client} permissions={moderator} messages={conduitMessages.en}>
        <ArticlePage />
      </Providers>,
    );
    expect(await screen.findByText("Theirs")).toBeTruthy();
    const buttons = screen.getAllByRole("button", { name: /^Remove/ });
    expect(buttons).toHaveLength(2);
    window.confirm = () => true;
    screen.getByRole("button", { name: "Remove: Theirs" }).click();
    await screen.findByText("Theirs");
    expect(calls.find((c) => c.method === "DELETE")?.options).toEqual({ path: { articleId: "a2" } });
  });

  it("is offered to a moderator on every comment", async () => {
    const { client } = fakeClient({ "GET /api/v1/comments": list([comment("c1", "First", me), comment("c2", "Second", someone)]) });
    render(
      <Providers client={client} permissions={moderator} messages={conduitMessages.en}>
        <CommentPage />
      </Providers>,
    );
    expect(await screen.findByText("Second")).toBeTruthy();
    expect(screen.getAllByRole("button", { name: /^Remove/ })).toHaveLength(2);
  });

  it("needs Moderate: Delete alone does not show it", async () => {
    const { client } = fakeClient({ "GET /api/v1/articles": list([article("a2", "Theirs", someone)]) });
    render(
      <Providers client={client} permissions={["Conduit.Articles.Read", "Conduit.Articles.Delete"]} messages={conduitMessages.en}>
        <ArticlePage />
      </Providers>,
    );
    expect(await screen.findByText("Theirs")).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Remove/ })).toBeNull();
  });
});

describe("the screens a person may open", () => {
  const access = (permissions: readonly string[]) => createAccess({ tenantId: "00000000-0000-0000-0000-000000000000", permissions: [...permissions], features: {} });

  it("gives a member the articles and comments and no Account screen", () => {
    const routes = registry.routes(access(member)).map((r) => r.id);
    const menu = registry.menu(access(member)).map((m) => m.id);
    expect(routes).toContain("conduit.articles");
    expect(routes).toContain("conduit.comments");
    expect(routes.filter((r) => r.startsWith("conduit.accounts"))).toEqual([]);
    expect(menu).not.toContain("conduit.menu.accounts");
  });

  it("gives a moderator the Account screen", () => {
    expect(registry.routes(access(moderator)).map((r) => r.id)).toContain("conduit.accounts");
    expect(registry.menu(access(moderator)).map((m) => m.id)).toContain("conduit.menu.accounts");
  });
});
