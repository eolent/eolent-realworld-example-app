import { createMemoryHistory } from "@tanstack/react-router";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { App, createQueryClient } from "./App";
import { createSiteRouter } from "./router";
import { createSiteSession, tokenKey } from "./session";
import { aUser, fakeFetch, memoryStorage, type Answer } from "./test-support";

const article = {
  slug: "a-1",
  title: "First <b>post</b>",
  description: "About it",
  tagList: ["dragons", "training"],
  createdAt: "2026-01-20T10:00:00.000Z",
  updatedAt: "2026-01-20T10:00:00.000Z",
  favorited: false,
  favoritesCount: 2,
  author: { username: "johndoe", bio: null, image: null, following: false },
};
const lists: Record<string, Answer> = {
  "GET /articles": { status: 200, body: { articles: [article], articlesCount: 15 } },
  "GET /tags": { status: 200, body: { tags: ["dragons", "training"] } },
};

function renderAt(path: string, table: Record<string, Answer>, token?: string) {
  const storage = memoryStorage(token ? { [tokenKey]: token } : {});
  const fake = fakeFetch(table);
  const session = createSiteSession({ baseUrl: "http://api.test/api", storage, fetch: fake.fetch });
  const router = createSiteRouter({ history: createMemoryHistory({ initialEntries: [path] }) });
  const view = render(<App session={session} router={router} queryClient={createQueryClient()} />);
  return { view, router, storage, fake, session };
}

afterEach(cleanup);

describe("the layout", () => {
  it("shows Home, Sign in and Sign up to a visitor", async () => {
    const { view } = renderAt("/", lists);
    await screen.findByText("First <b>post</b>");
    const hrefs = [...view.container.querySelectorAll("nav.navbar a.nav-link")].map((a) => a.getAttribute("href"));
    expect(hrefs).toEqual(["/", "/login", "/register"]);
    expect(view.container.querySelector("footer a.logo-font")?.getAttribute("href")).toBe("/");
  });

  it("shows the editor, settings and profile links to a signed-in user, with the default avatar", async () => {
    const { view } = renderAt("/", { ...lists, "GET /user": { status: 200, body: { user: aUser } } }, "t");
    await screen.findByText("jane");
    const hrefs = [...view.container.querySelectorAll("nav.navbar a.nav-link")].map((a) => a.getAttribute("href"));
    expect(hrefs).toEqual(["/", "/editor", "/settings", "/profile/jane"]);
    expect(view.container.querySelector("img.user-pic")?.getAttribute("src")).toContain("default-avatar.svg");
  });

  it("says Connecting and keeps the token when the user cannot be read, and the feed still loads", async () => {
    const { view, storage } = renderAt("/", { ...lists, "GET /user": { status: 500, body: { errors: { server: ["down"] } } } }, "precious");
    await screen.findByText(/Connecting/);
    await screen.findByText("First <b>post</b>");
    expect(storage.getItem(tokenKey)).toBe("precious");
    expect(view.container.querySelector('nav.navbar a[href="/login"]')).not.toBeNull();
  });

  it("renders the not-found page for an unknown route, inside the layout", async () => {
    const { view } = renderAt("/no/such/page", lists);
    await screen.findByText("Page not found");
    expect(view.container.querySelector("nav.navbar")).not.toBeNull();
  });
});

describe("the home page", () => {
  it("renders the list item's text as text, with the tags in order, and the pagination of 15 articles", async () => {
    const { view } = renderAt("/", lists);
    await screen.findByText("First <b>post</b>");
    expect(view.container.querySelector(".article-preview h1 b")).toBeNull();
    expect([...view.container.querySelectorAll(".article-preview .tag-list li")].map((li) => li.textContent)).toEqual(["dragons", "training"]);
    const pages = [...view.container.querySelectorAll(".pagination .page-item")];
    expect(pages.map((p) => p.textContent)).toEqual(["1", "2"]);
    expect(pages[0]?.className).toContain("active");
    expect(pages[1]?.querySelector("a")?.getAttribute("href")).toBe("/?page=2");
  });

  it("asks the second page with offset 10 and marks it active", async () => {
    const { view, fake } = renderAt("/tag/dragons?page=2", lists);
    await screen.findByText("First <b>post</b>");
    const call = fake.calls.find((c) => c.url.includes("/articles?"));
    expect(call?.url).toContain("tag=dragons");
    expect(call?.url).toContain("offset=10");
    expect(call?.url).toContain("limit=10");
    expect(view.container.querySelector(".feed-toggle .nav-link.active")?.textContent).toContain("dragons");
    expect(view.container.querySelector(".pagination .page-item.active")?.textContent).toBe("2");
  });

  it("sends a visitor who asks for their feed to the sign-in page", async () => {
    const { router } = renderAt("/?feed=following", lists);
    await waitFor(() => expect(router.state.location.pathname).toBe("/login"));
  });

  it("keeps the banner and the feed toggle when the API fails", async () => {
    const { view } = renderAt("/", { "GET /articles": new TypeError("Failed to fetch"), "GET /tags": { status: 500 } });
    await screen.findByText(/Unable to connect/);
    expect(view.container.querySelector(".banner")).not.toBeNull();
    expect(view.container.querySelector(".feed-toggle")).not.toBeNull();
  });
});

describe("protected pages", () => {
  it.each(["/editor", "/settings"])("send a visitor from %s to the sign-in page", async (path) => {
    const { router } = renderAt(path, lists);
    await waitFor(() => expect(router.state.location.pathname).toBe("/login"));
  });

  it("drop a refused token and send the visitor to sign in", async () => {
    const { router, storage } = renderAt("/settings", { ...lists, "GET /user": { status: 401, body: { errors: { token: ["is invalid"] } } } }, "bad");
    await waitFor(() => expect(router.state.location.pathname).toBe("/login"));
    expect(storage.getItem(tokenKey)).toBeNull();
  });
});

describe("the sign-in page", () => {
  it("lists the API's errors and stays on the page", async () => {
    const { view, router } = renderAt("/login", { ...lists, "POST /users/login": { status: 401, body: { errors: { "email or password": ["is invalid"] } } } });
    await screen.findByRole("heading", { name: "Sign in" });
    fireEvent.change(view.container.querySelector('input[name="email"]')!, { target: { value: "a@b.c" } });
    fireEvent.change(view.container.querySelector('input[name="password"]')!, { target: { value: "wrongpass" } });
    fireEvent.submit(view.container.querySelector("form")!);
    await screen.findByText("email or password is invalid");
    expect(view.container.querySelector("ul.error-messages")).not.toBeNull();
    expect(router.state.location.pathname).toBe("/login");
  });
});
