import { useEffect } from "react";
import type { ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { api } from "../api/client.ts";
import { A, ArticleList, useAuth } from "../app.tsx";
import type { ListKind } from "../app.tsx";

function Tags(): ReactNode {
  const result = useQuery({ queryKey: ["tags"], queryFn: async () => ((await api.get("/tags")) as { tags?: string[] } | undefined)?.tags ?? [] });
  return (
    <div className="sidebar">
      <p>Popular Tags</p>
      {result.isPending ? (
        <div>Loading tags...</div>
      ) : result.isError ? (
        <div>The tags could not be loaded.</div>
      ) : result.data.length === 0 ? (
        <div>No tags are here... yet.</div>
      ) : (
        <div className="tag-list">
          {result.data.map((tag) => (
            <A key={tag} href={`/tag/${encodeURIComponent(tag)}`} className="tag-pill tag-default">
              {tag}
            </A>
          ))}
        </div>
      )}
    </div>
  );
}

/** The home page: the global feed (/), the caller's feed (/?feed=following) or a tag (/tag/:tag), each with ?page=N. */
export function Home(props: { readonly feed: "following" | undefined; readonly tag: string | undefined; readonly page: number }): ReactNode {
  const state = useAuth();
  const navigate = useNavigate();
  const following = props.feed === "following" && props.tag === undefined;
  useEffect(() => {
    if (following && state.status === "unauthenticated") {
      void navigate({ to: "/login", replace: true });
    }
  }, [following, state.status, navigate]);
  const list: ListKind = props.tag !== undefined ? { kind: "tag", value: props.tag } : following ? { kind: "feed" } : { kind: "global" };
  const base = props.tag !== undefined ? `/tag/${encodeURIComponent(props.tag)}` : following ? "/?feed=following" : "/";
  const hrefOf = (page: number): string => (page <= 1 ? base : `${base}${base.includes("?") ? "&" : "?"}page=${page}`);
  return (
    <div className="home-page">
      <div className="banner">
        <div className="container">
          <h1 className="logo-font">conduit</h1>
          <p>A place to share your knowledge.</p>
        </div>
      </div>
      <div className="container page">
        <div className="row">
          <div className="col-md-9">
            <div className="feed-toggle">
              <ul className="nav nav-pills outline-active">
                {state.status === "authenticated" ? (
                  <li className="nav-item">
                    <A href="/?feed=following" className={following ? "nav-link active" : "nav-link"}>
                      Your Feed
                    </A>
                  </li>
                ) : null}
                <li className="nav-item">
                  <A href="/" className={!following && props.tag === undefined ? "nav-link active" : "nav-link"}>
                    Global Feed
                  </A>
                </li>
                {props.tag === undefined ? null : (
                  <li className="nav-item">
                    <A href={base} className="nav-link active">
                      # {props.tag}
                    </A>
                  </li>
                )}
              </ul>
            </div>
            {following && state.status !== "authenticated" ? (
              <div className="article-preview">Loading articles...</div>
            ) : (
              <ArticleList
                key={`${list.kind}:${props.tag ?? ""}`}
                list={list}
                page={props.page}
                hrefOf={hrefOf}
                {...(following
                  ? {
                      empty: (
                        <div className="empty-feed-message article-preview">
                          Your feed is empty. Follow some authors to see their articles here, or browse the <a href="/">global feed</a>.
                        </div>
                      ),
                    }
                  : {})}
              />
            )}
          </div>
          <div className="col-md-3">
            <Tags />
          </div>
        </div>
      </div>
    </div>
  );
}
