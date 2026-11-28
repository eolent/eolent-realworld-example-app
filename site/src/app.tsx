// What the pages share: the auth session of the site, the navigation, the error list, the article list with its pagination and the meta of an article.
import { useEffect, useSyncExternalStore } from "react";
import type { MouseEvent, ReactNode } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate, useRouterState } from "@tanstack/react-router";
import { api, messagesOf } from "./api/client.ts";
import type { Article } from "./api/client.ts";
import { createAuth } from "./auth.ts";
import type { AuthSnapshot } from "./auth.ts";
import { avatarOf, formatDate, pageSize, pagesOf } from "./format.ts";

export const auth = createAuth(api, window.localStorage);

export function useAuth(): AuthSnapshot {
  return useSyncExternalStore(auth.subscribe, auth.snapshot);
}

/** The pages that need a signed-in user send an anonymous visitor to /login (a user whose token could not be checked yet stays). */
export function useRequireAuth(): AuthSnapshot {
  const state = useAuth();
  const navigate = useNavigate();
  useEffect(() => {
    if (state.status === "unauthenticated") {
      void navigate({ to: "/login", replace: true });
    }
  }, [state.status, navigate]);
  return state;
}

/** An anchor that the router follows without reloading the page. */
export function A(props: { readonly href: string; readonly className?: string; readonly children?: ReactNode }): ReactNode {
  const navigate = useNavigate();
  return (
    <a
      href={props.href}
      className={props.className}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
          return;
        }
        event.preventDefault();
        void navigate({ href: props.href });
      }}
    >
      {props.children}
    </a>
  );
}

export function usePathname(): string {
  return useRouterState({ select: (s) => s.location.pathname });
}

export function ErrorList(props: { readonly messages: readonly string[] }): ReactNode {
  if (props.messages.length === 0) {
    return null;
  }
  return (
    <ul className="error-messages">
      {props.messages.map((m, i) => (
        <li key={i}>{m}</li>
      ))}
    </ul>
  );
}

export const profileHref = (username: string): string => `/profile/${encodeURIComponent(username)}`;
export const articleHref = (slug: string): string => `/article/${encodeURIComponent(slug)}`;

export function ArticleMeta(props: { readonly article: Article; readonly children?: ReactNode }): ReactNode {
  const author = props.article.author;
  return (
    <div className="article-meta">
      <A href={profileHref(author.username)}>
        <img src={avatarOf(author.image)} alt={author.username} />
      </A>
      <div className="info">
        <A href={profileHref(author.username)} className="author">
          {author.username}
        </A>
        <span className="date">{formatDate(props.article.createdAt)}</span>
      </div>
      {props.children}
    </div>
  );
}

/** Favorites or unfavorites an article; an anonymous visitor goes to /login. Resolves with the changed article. */
export async function toggleFavorite(article: Article): Promise<Article | undefined> {
  const path = { slug: article.slug };
  const answer = (article.favorited ? await api.delete("/articles/{slug}/favorite", { path }) : await api.post("/articles/{slug}/favorite", { path })) as { article?: Article } | undefined;
  return answer?.article;
}

function ArticlePreview(props: { readonly article: Article }): ReactNode {
  const state = useAuth();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const article = props.article;
  return (
    <div className="article-preview">
      <ArticleMeta article={article}>
        <button
          type="button"
          className={`btn btn-sm pull-xs-right ${article.favorited ? "btn-primary" : "btn-outline-primary"}`}
          onClick={() => {
            if (state.status !== "authenticated") {
              void navigate({ to: "/login" });
              return;
            }
            toggleFavorite(article).then(
              () => queries.invalidateQueries({ queryKey: ["articles"] }),
              () => undefined,
            );
          }}
        >
          <i className="ion-heart"></i> {article.favoritesCount}
        </button>
      </ArticleMeta>
      <A href={articleHref(article.slug)} className="preview-link">
        <h1>{article.title}</h1>
        <p>{article.description}</p>
        <span>Read more...</span>
        <ul className="tag-list">
          {article.tagList.map((tag) => (
            <li key={tag} className="tag-default tag-pill tag-outline">
              {tag}
            </li>
          ))}
        </ul>
      </A>
    </div>
  );
}

/** Which list: the global one, the caller's feed, or one filtered by tag, author or favorited. */
export type ListKind = { readonly kind: "global" } | { readonly kind: "feed" } | { readonly kind: "tag" | "author" | "favorited"; readonly value: string };

interface ListAnswer {
  readonly articles: Article[];
  readonly articlesCount: number;
}

async function loadArticles(list: ListKind, page: number): Promise<ListAnswer> {
  const paging = { limit: pageSize, offset: (page - 1) * pageSize };
  const answer =
    list.kind === "feed"
      ? await api.get("/articles/feed", { query: paging })
      : list.kind === "global"
        ? await api.get("/articles", { query: paging })
        : // The filter comes first in the query string (the address that clients, and the e2e mocks, match on).
          await api.get("/articles", { query: { [list.kind]: list.value, ...paging } });
  const body = answer as Partial<ListAnswer> | undefined;
  return { articles: Array.isArray(body?.articles) ? body.articles : [], articlesCount: typeof body?.articlesCount === "number" ? body.articlesCount : 0 };
}

export function ArticleList(props: { readonly list: ListKind; readonly page: number; readonly hrefOf: (page: number) => string; readonly empty?: ReactNode }): ReactNode {
  const state = useAuth();
  const key = ["articles", props.list.kind, "value" in props.list ? props.list.value : "", props.page, state.user?.username ?? ""];
  const result = useQuery({ queryKey: key, queryFn: () => loadArticles(props.list, props.page), enabled: state.status !== "loading" || props.list.kind !== "feed" });
  if (result.isPending) {
    return <div className="article-preview">Loading articles...</div>;
  }
  if (result.isError) {
    return (
      <div className="article-preview">
        <ErrorList messages={messagesOf(result.error)} />
      </div>
    );
  }
  const { articles, articlesCount } = result.data;
  if (articles.length === 0) {
    return props.empty ?? <div className="article-preview">No articles are here... yet.</div>;
  }
  const pages = pagesOf(articlesCount);
  return (
    <>
      {articles.map((article) => (
        <ArticlePreview key={article.slug} article={article} />
      ))}
      {pages.length > 1 ? (
        <nav>
          <ul className="pagination">
            {pages.map((p) => (
              <li key={p} className={p === props.page ? "page-item active" : "page-item"}>
                <A href={props.hrefOf(p)} className="page-link">
                  {String(p)}
                </A>
              </li>
            ))}
          </ul>
        </nav>
      ) : null}
    </>
  );
}
