// The routes of the routing specification and the selectors contract, code-based (TanStack Router). An unknown path renders the not-found page inside the layout; every route is a deep link (the
// server answers index.html for any path, so a refresh works anywhere).
import { createRootRoute, createRoute, createRouter } from "@tanstack/react-router";
import { Layout, NotFound } from "./components/Layout";
import { parsePage } from "./format";
import { ArticlePage } from "./pages/Article";
import { AuthPage } from "./pages/Auth";
import { EditorPage } from "./pages/Editor";
import { HomePage } from "./pages/Home";
import { ProfilePage } from "./pages/Profile";
import { SettingsPage } from "./pages/Settings";

export interface HomeSearch {
  readonly feed?: "following";
  readonly page?: number;
}
export interface PageSearch {
  readonly page?: number;
}

/** The search of the home page: `feed=following` and a page above 1; anything else is dropped. */
export function homeSearch(search: Record<string, unknown>): HomeSearch {
  const page = parsePage(search.page);
  return { ...(search.feed === "following" ? { feed: "following" as const } : {}), ...(page > 1 ? { page } : {}) };
}
export interface AuthSearch {
  readonly redirect?: string;
}
/** The search of the sign-in and sign-up pages: `redirect`, a path of this site to return to (one slash, no scheme); anything else is dropped, so it never leads off the site. */
export function authSearch(search: Record<string, unknown>): AuthSearch {
  const target = search.redirect;
  return typeof target === "string" && /^\/(?![\/\\])/.test(target) && !/[\u0000-\u001f]/.test(target) ? { redirect: target } : {};
}
export function pageSearch(search: Record<string, unknown>): PageSearch {
  const page = parsePage(search.page);
  return page > 1 ? { page } : {};
}

const rootRoute = createRootRoute({ component: Layout, notFoundComponent: NotFound });

const homeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/",
  validateSearch: homeSearch,
  component: function Home() {
    const search = homeRoute.useSearch();
    return <HomePage feed={search.feed} tag={undefined} page={search.page ?? 1} />;
  },
});
const tagRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/tag/$tag",
  validateSearch: pageSearch,
  component: function Tag() {
    const { tag } = tagRoute.useParams();
    const search = tagRoute.useSearch();
    return <HomePage key={tag} feed={undefined} tag={tag} page={search.page ?? 1} />;
  },
});
const loginRoute = createRoute({ getParentRoute: () => rootRoute, path: "/login",
  validateSearch: authSearch,
  component: function Login() {
    return <AuthPage key="login" mode="login" redirect={loginRoute.useSearch().redirect} />;
  },
});
const registerRoute = createRoute({ getParentRoute: () => rootRoute, path: "/register",
  validateSearch: authSearch,
  component: function Register() {
    return <AuthPage key="register" mode="register" redirect={registerRoute.useSearch().redirect} />;
  },
});
const settingsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/settings", component: SettingsPage });
const newArticleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/editor", component: () => <EditorPage /> });
const editArticleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/editor/$slug",
  component: function Edit() {
    const { slug } = editArticleRoute.useParams();
    return <EditorPage slug={slug} />;
  },
});
const articleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/article/$slug",
  component: function Read() {
    const { slug } = articleRoute.useParams();
    return <ArticlePage key={slug} slug={slug} />;
  },
});
const profileRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/profile/$username",
  validateSearch: pageSearch,
  component: function Authored() {
    const { username } = profileRoute.useParams();
    const search = profileRoute.useSearch();
    return <ProfilePage key={username} username={username} favorites={false} page={search.page ?? 1} />;
  },
});
const favoritesRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/profile/$username/favorites",
  validateSearch: pageSearch,
  component: function Favorited() {
    const { username } = favoritesRoute.useParams();
    const search = favoritesRoute.useSearch();
    return <ProfilePage key={username} username={username} favorites page={search.page ?? 1} />;
  },
});

export const routeTree = rootRoute.addChildren([
  homeRoute,
  tagRoute,
  loginRoute,
  registerRoute,
  settingsRoute,
  newArticleRoute,
  editArticleRoute,
  articleRoute,
  profileRoute,
  favoritesRoute,
]);

export function createSiteRouter(options: { readonly history?: Parameters<typeof createRouter>[0]["history"] } = {}) {
  return createRouter({ routeTree, defaultNotFoundComponent: NotFound, ...(options.history ? { history: options.history } : {}) });
}

declare module "@tanstack/react-router" {
  interface Register {
    router: ReturnType<typeof createSiteRouter>;
  }
}
