// The routes of the routing specification and the selectors contract, on TanStack Router. An unknown address shows "Page not found" inside the layout.
import { createRootRoute, createRoute, createRouter, useParams, useSearch } from "@tanstack/react-router";
import type { ReactNode } from "react";
import { pageOf } from "./format.ts";
import { Layout, NotFound } from "./layout.tsx";
import { AccountForm } from "./pages/account.tsx";
import { ArticlePage } from "./pages/article.tsx";
import { Editor } from "./pages/editor.tsx";
import { Home } from "./pages/home.tsx";
import { ProfilePage } from "./pages/profile.tsx";
import { Settings } from "./pages/settings.tsx";

interface PageSearch {
  readonly page?: number;
}

interface HomeSearch extends PageSearch {
  readonly feed?: "following";
}

const pageSearch = (search: Record<string, unknown>): PageSearch => {
  const page = pageOf(search.page);
  return page > 1 ? { page } : {};
};

const homeSearch = (search: Record<string, unknown>): HomeSearch => ({ ...(search.feed === "following" ? { feed: "following" as const } : {}), ...pageSearch(search) });

const rootRoute = createRootRoute({ component: Layout, notFoundComponent: NotFound });

function HomeRoute(): ReactNode {
  const search = useSearch({ from: "/" });
  return <Home feed={search.feed} tag={undefined} page={search.page ?? 1} />;
}

function TagRoute(): ReactNode {
  const { tag } = useParams({ from: "/tag/$tag" });
  const search = useSearch({ from: "/tag/$tag" });
  return <Home key={tag} feed={undefined} tag={tag} page={search.page ?? 1} />;
}

function ArticleRoute(): ReactNode {
  const { slug } = useParams({ from: "/article/$slug" });
  return <ArticlePage key={slug} slug={slug} />;
}

function EditRoute(): ReactNode {
  const { slug } = useParams({ from: "/editor/$slug" });
  return <Editor key={slug} slug={slug} />;
}

function ProfileRoute(): ReactNode {
  const { username } = useParams({ from: "/profile/$username" });
  const search = useSearch({ from: "/profile/$username" });
  return <ProfilePage key={username} username={username} favorites={false} page={search.page ?? 1} />;
}

function FavoritesRoute(): ReactNode {
  const { username } = useParams({ from: "/profile/$username/favorites" });
  const search = useSearch({ from: "/profile/$username/favorites" });
  return <ProfilePage key={`${username}/favorites`} username={username} favorites page={search.page ?? 1} />;
}

const routeTree = rootRoute.addChildren([
  createRoute({ getParentRoute: () => rootRoute, path: "/", validateSearch: homeSearch, component: HomeRoute }),
  createRoute({ getParentRoute: () => rootRoute, path: "/tag/$tag", validateSearch: pageSearch, component: TagRoute }),
  createRoute({ getParentRoute: () => rootRoute, path: "/login", component: () => <AccountForm key="login" mode="login" /> }),
  createRoute({ getParentRoute: () => rootRoute, path: "/register", component: () => <AccountForm key="register" mode="register" /> }),
  createRoute({ getParentRoute: () => rootRoute, path: "/settings", component: Settings }),
  createRoute({ getParentRoute: () => rootRoute, path: "/editor", component: () => <Editor key="new" slug={undefined} /> }),
  createRoute({ getParentRoute: () => rootRoute, path: "/editor/$slug", component: EditRoute }),
  createRoute({ getParentRoute: () => rootRoute, path: "/article/$slug", component: ArticleRoute }),
  createRoute({ getParentRoute: () => rootRoute, path: "/profile/$username", validateSearch: pageSearch, component: ProfileRoute }),
  createRoute({ getParentRoute: () => rootRoute, path: "/profile/$username/favorites", validateSearch: pageSearch, component: FavoritesRoute }),
]);

export const router = createRouter({ routeTree, defaultNotFoundComponent: NotFound, scrollRestoration: true });

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
