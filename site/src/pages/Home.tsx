import { useQuery } from "@tanstack/react-query";
import { Link, Navigate } from "@tanstack/react-router";
import type { ReactNode } from "react";
import { errorMessages } from "../api";
import { ArticleList } from "../components/ArticleList";
import { ErrorList } from "../components/ErrorList";
import { useClient, useSessionState } from "../hooks";

function PopularTags(): ReactNode {
  const client = useClient();
  const tags = useQuery({
    queryKey: ["tags"],
    queryFn: async ({ signal }) => {
      const answer: unknown = await client.get("/tags", { signal });
      const list = typeof answer === "object" && answer !== null ? (answer as { tags?: unknown }).tags : undefined;
      if (!Array.isArray(list)) {
        throw new Error("The tags could not be read.");
      }
      return list.filter((t): t is string => typeof t === "string");
    },
  });
  return (
    <div className="sidebar">
      <p>Popular Tags</p>
      {tags.isPending ? (
        <div>Loading tags...</div>
      ) : tags.isError ? (
        <ErrorList messages={errorMessages(tags.error).map(() => "The tags could not be loaded.").slice(0, 1)} />
      ) : tags.data.length === 0 ? (
        <div>No tags are here... yet.</div>
      ) : (
        <div className="tag-list">
          {tags.data.map((tag) => (
            <Link key={tag} to="/tag/$tag" params={{ tag }} className="tag-pill tag-default" activeProps={{}}>
              {tag}
            </Link>
          ))}
        </div>
      )}
    </div>
  );
}

/** The home page: the global feed, the caller's feed (`?feed=following`) or the articles of a tag (`/tag/:tag`), with the page in `?page=N`. */
export function HomePage(props: { readonly feed: "following" | undefined; readonly tag: string | undefined; readonly page: number }): ReactNode {
  const { state } = useSessionState();
  if (props.feed === "following" && state === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  const signedIn = state === "authenticated";
  const tab = props.tag !== undefined ? "tag" : props.feed === "following" ? "feed" : "global";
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
                {signedIn ? (
                  <li className="nav-item">
                    <Link className={tab === "feed" ? "nav-link active" : "nav-link"} activeProps={{}} to="/" search={{ feed: "following" }}>
                      Your Feed
                    </Link>
                  </li>
                ) : null}
                <li className="nav-item">
                  <Link className={tab === "global" ? "nav-link active" : "nav-link"} activeProps={{}} to="/" search={{}}>
                    Global Feed
                  </Link>
                </li>
                {props.tag !== undefined ? (
                  <li className="nav-item">
                    <Link className="nav-link active" activeProps={{}} to="/tag/$tag" params={{ tag: props.tag }}>
                      <i className="ion-pound"></i> {props.tag}
                    </Link>
                  </li>
                ) : null}
              </ul>
            </div>
            {tab === "feed" && state === "loading" ? (
              <div className="feed-status">Loading articles...</div>
            ) : (
              <ArticleList
                filter={tab === "feed" ? { feed: true } : props.tag !== undefined ? { tag: props.tag } : {}}
                page={props.page}
                emptyMessage={
                  tab === "feed" ? (
                    <>
                      Your feed is empty. Follow some authors to see their articles here, or{" "}
                      <Link to="/" activeProps={{}}>
                        explore all articles
                      </Link>
                      .
                    </>
                  ) : undefined
                }
              />
            )}
          </div>
          <div className="col-md-3">
            <PopularTags />
          </div>
        </div>
      </div>
    </div>
  );
}
