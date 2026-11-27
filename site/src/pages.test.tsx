// The pages of the second half (article, comments, profile, sign-in's way back), rendered whole on a memory history: what the Playwright files do not reach.
import { createMemoryHistory } from "@tanstack/react-router";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { App, createQueryClient } from "./App";
import { authSearch, createSiteRouter } from "./router";
import { createSiteSession, tokenKey } from "./session";
import { aUser, fakeFetch, memoryStorage, type Answer } from "./test-support";

const author = { username: "johndoe", bio: null, image: null, following: false };
const article = {
  slug: "a-1",
  title: "Title",
  description: "About it",
  body: "Hello <script>window.pwned = 1</script> and <img src=x onerror=alert(1)>",
  tagList: ["zeta", "alpha"],
  createdAt: "2026-01-20T10:00:00.000Z",
  updatedAt: "2026-01-20T10:00:00.000Z",
  favorited: false,
  favoritesCount: 0,
  author,
};
const comments = [
  { id: 1, body: "<b>mine</b>", createdAt: "2026-01-21T10:00:00.000Z", updatedAt: "2026-01-21T10:00:00.000Z", author: { ...author, username: "jane" } },
  { id: 2, body: "theirs", createdAt: "2026-01-21T09:00:00.000Z", updatedAt: "2026-01-21T09:00:00.000Z", author },
];
const articlePage: Record<string, Answer> = {
  "GET /articles/a-1": { status: 200, body: { article } },
  "GET /articles/a-1/comments": { status: 200, body: { comments } },
};

function renderAt(path: string, table: Record<string, Answer>, token?: string) {
  const storage = memoryStorage(token ? { [tokenKey]: token } : {});
  const fake = fakeFetch(table);
  const session = createSiteSession({ baseUrl: "http://api.test/api", storage, fetch: fake.fetch });
  const router = createSiteRouter({ history: createMemoryHistory({ initialEntries: [path] }) });
  const view = render(<App session={session} router={router} queryClient={createQueryClient()} />);
  return { view, router, storage, fake };
}

afterEach(cleanup);

describe("the article page", () => {
  it("renders the body's markup as text, keeps the tag order and inserts no element from the API", async () => {
    const { view } = renderAt("/article/a-1", articlePage);
    await screen.findByRole("heading", { name: "Title" });
    const content = view.container.querySelector(".article-content")!;
    expect(content.querySelector("script, img")).toBeNull();
    expect(content.textContent).toContain("<script>");
    expect([...content.querySelectorAll(".tag-list li")].map((li) => li.textContent)).toEqual(["zeta", "alpha"]);
    expect((window as unknown as { pwned?: number }).pwned).toBeUndefined();
  });

  it("offers a visitor sign-in with the way back, and leaves the bare /login to the navbar", async () => {
    const { view } = renderAt("/article/a-1", articlePage);
    await screen.findByText("theirs");
    expect(view.container.querySelectorAll('a[href="/login"]')).toHaveLength(1);
    expect(view.container.querySelector('nav.navbar a[href="/login"]')).not.toBeNull();
    expect(view.container.querySelector('a[href="/login?redirect=%2Farticle%2Fa-1"]')).not.toBeNull();
    expect(view.container.querySelector('textarea[placeholder="Write a comment..."]')).toBeNull();
    expect(view.container.querySelector(".mod-options")).toBeNull();
  });

  it("shows the author Edit and Delete, and only the own comment's delete", async () => {
    const { view } = renderAt("/article/a-1", { ...articlePage, "GET /user": { status: 200, body: { user: { ...aUser, username: "johndoe" } } } }, "t");
    await screen.findAllByText("Edit Article");
    expect(screen.getAllByText("Delete Article")).toHaveLength(2);
    expect(screen.queryByText(/Favorite Article/)).toBeNull();
    await screen.findByText("theirs");
    expect(view.container.querySelectorAll(".mod-options")).toHaveLength(1);
  });

  it("shows another reader Follow and Favorite, the comment form, and the comment's markup as text", async () => {
    const { view } = renderAt("/article/a-1", { ...articlePage, "GET /user": { status: 200, body: { user: aUser } } }, "t");
    await screen.findByText("<b>mine</b>");
    expect(screen.queryByText("Edit Article")).toBeNull();
    expect(screen.getAllByText(/Favorite Article/)).toHaveLength(2);
    expect(screen.getAllByText(/Follow johndoe/).length).toBeGreaterThan(0);
    expect(view.container.querySelector(".card-text b")).toBeNull();
    expect(view.container.querySelectorAll(".mod-options")).toHaveLength(1);
    expect(view.container.querySelector('textarea[placeholder="Write a comment..."]')).not.toBeNull();
  });
});

describe("the profile page", () => {
  it("renders a null bio as an empty paragraph and shows no e-mail address", async () => {
    const { view } = renderAt("/profile/johndoe", {
      "GET /profiles/johndoe": { status: 200, body: { profile: author } },
      "GET /articles": { status: 200, body: { articles: [], articlesCount: 0 } },
    });
    await screen.findByRole("heading", { name: "johndoe" });
    const bio = view.container.querySelector(".user-info p");
    expect(bio).not.toBeNull();
    expect(bio?.textContent).toBe("");
    expect(view.container.textContent).not.toContain("null");
    expect(view.container.textContent).not.toContain("@");
    expect(view.container.querySelector(".user-img")?.getAttribute("src")).toContain("default-avatar.svg");
  });
});

describe("the sign-in page's way back", () => {
  it("accepts a path of this site only", () => {
    expect(authSearch({ redirect: "/article/a-1" })).toEqual({ redirect: "/article/a-1" });
    for (const bad of ["//evil.test", "/\\evil.test", "https://evil.test", "javascript:alert(1)", "article", 5, "/a\nb"]) {
      expect(authSearch({ redirect: bad })).toEqual({});
    }
  });

  it("returns to the article after signing in", async () => {
    const { view, router } = renderAt("/login?redirect=%2Farticle%2Fa-1", {
      ...articlePage,
      "POST /users/login": { status: 200, body: { user: aUser } },
    });
    await screen.findByRole("heading", { name: "Sign in" });
    fireEvent.change(view.container.querySelector('input[name="email"]')!, { target: { value: "jane@example.com" } });
    fireEvent.change(view.container.querySelector('input[name="password"]')!, { target: { value: "password1" } });
    fireEvent.submit(view.container.querySelector("form")!);
    await waitFor(() => expect(router.state.location.pathname).toBe("/article/a-1"));
  });
});
