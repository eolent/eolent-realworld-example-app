import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { useState, type ReactNode } from "react";
import { articlesOf, errorMessages, type Article, type ArticleItem } from "../api";
import { pageSize } from "../config";
import { avatarOf, formatDate, pageCount, pageNumbers } from "../format";
import { useClient, useSessionState } from "../hooks";
import { ErrorList } from "./ErrorList";

/** Which articles a list shows. */
export interface ListFilter {
  readonly feed?: boolean;
  readonly tag?: string;
  readonly author?: string;
  readonly favorited?: string;
}

/** The query of a list page: offset and limit of the page, and the filter. */
export function listQuery(filter: ListFilter, page: number): { tag?: string; author?: string; favorited?: string; offset: number; limit: number } {
  return {
    ...(filter.tag !== undefined ? { tag: filter.tag } : {}),
    ...(filter.author !== undefined ? { author: filter.author } : {}),
    ...(filter.favorited !== undefined ? { favorited: filter.favorited } : {}),
    offset: (page - 1) * pageSize,
    limit: pageSize,
  };
}

/** The favorite button of a preview or an article: outline when not favorited, filled when favorited; a visitor is sent to sign in. */
export function FavoriteButton(props: {
  readonly article: Pick<Article, "slug" | "favorited" | "favoritesCount">;
  readonly className?: string;
  readonly children?: (favorited: boolean, count: number) => ReactNode;
  readonly onError?: (messages: string[]) => void;
}): ReactNode {
  const { state } = useSessionState();
  const client = useClient();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const [busy, setBusy] = useState(false);
  const [override, setOverride] = useState<{ readonly favorited: boolean; readonly count: number; readonly of: typeof props.article } | null>(null);
  const favorited = override?.of === props.article ? override.favorited : props.article.favorited;
  const count = override?.of === props.article ? override.count : props.article.favoritesCount;
  const click = async (): Promise<void> => {
    if (state !== "authenticated") {
      await navigate({ to: "/login" });
      return;
    }
    setBusy(true);
    try {
      const answer = favorited
        ? await client.delete("/articles/{slug}/favorite", { path: { slug: props.article.slug } })
        : await client.post("/articles/{slug}/favorite", { path: { slug: props.article.slug } });
      const article = (answer as { article?: Article } | undefined)?.article;
      if (article && typeof article.favorited === "boolean") {
        setOverride({ favorited: article.favorited, count: article.favoritesCount, of: props.article });
      }
      props.onError?.([]);
      void queries.invalidateQueries({ queryKey: ["articles"] });
    } catch (error) {
      props.onError?.(errorMessages(error));
    } finally {
      setBusy(false);
    }
  };
  return (
    <button
      type="button"
      className={`btn btn-sm ${favorited ? "btn-primary" : "btn-outline-primary"} ${props.className ?? ""}`.trim()}
      disabled={busy}
      onClick={() => void click()}
    >
      {props.children ? (
        props.children(favorited, count)
      ) : (
        <>
          <i className="ion-heart"></i> {count}
        </>
      )}
    </button>
  );
}

export function ArticlePreview(props: { readonly article: ArticleItem }): ReactNode {
  const { article } = props;
  return (
    <div className="article-preview">
      <div className="article-meta">
        <Link to="/profile/$username" params={{ username: article.author.username }}>
          <img src={avatarOf(article.author.image)} alt="" />
        </Link>
        <div className="info">
          <Link to="/profile/$username" params={{ username: article.author.username }} className="author">
            {article.author.username}
          </Link>
          <span className="date">{formatDate(article.createdAt)}</span>
        </div>
        <FavoriteButton article={article} className="pull-xs-right" />
      </div>
      <Link to="/article/$slug" params={{ slug: article.slug }} className="preview-link">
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
      </Link>
    </div>
  );
}

/** The page links of a list; the current one is `active`. Each link keeps the rest of the URL's query (`feed`) and sets `page` (none for page 1). */
export function Pagination(props: { readonly page: number; readonly total: number }): ReactNode {
  const pages = pageNumbers(props.page, props.total);
  if (pages.length === 0) {
    return null;
  }
  return (
    <nav>
      <ul className="pagination">
        {pages.map((n, i) =>
          n === null ? (
            <li key={`gap-${String(i)}`} className="page-item disabled">
              <span className="page-link">…</span>
            </li>
          ) : (
            <li key={n} className={n === props.page ? "page-item active" : "page-item"}>
              <Link
                className="page-link"
                activeProps={{}}
                to="."
                search={(previous: Record<string, unknown>) => {
                  const { page: _page, ...rest } = previous;
                  return n === 1 ? rest : { ...rest, page: n };
                }}
              >
                {String(n)}
              </Link>
            </li>
          ),
        )}
      </ul>
    </nav>
  );
}

/** A list of articles with its pagination: the global list (with a filter) or the caller's feed. */
export function ArticleList(props: { readonly filter: ListFilter; readonly page: number; readonly emptyMessage?: ReactNode }): ReactNode {
  const { state, user } = useSessionState();
  const client = useClient();
  const query = listQuery(props.filter, props.page);
  const result = useQuery({
    queryKey: ["articles", props.filter.feed ? "feed" : "all", query, user?.username ?? null],
    enabled: state !== "loading",
    queryFn: async ({ signal }) =>
      articlesOf(
        props.filter.feed
          ? await client.get("/articles/feed", { query: { offset: query.offset, limit: query.limit }, signal })
          : await client.get("/articles", { query, signal }),
      ),
  });
  if (result.isPending) {
    return <div className="feed-status">Loading articles...</div>;
  }
  if (result.isError) {
    return (
      <div className="feed-status">
        <ErrorList messages={errorMessages(result.error)} />
        <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void result.refetch()}>
          Try again
        </button>
      </div>
    );
  }
  const { articles, articlesCount } = result.data;
  if (articles.length === 0) {
    return <div className="empty-feed-message">{props.emptyMessage ?? "No articles are here... yet."}</div>;
  }
  return (
    <>
      {articles.map((article) => (
        <ArticlePreview key={article.slug} article={article} />
      ))}
      <Pagination page={props.page} total={pageCount(articlesCount, pageSize)} />
    </>
  );
}
