import { useState } from "react";
import type { ReactNode } from "react";
import { ApiError } from "@eolent/api-client";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { api, messagesOf } from "../api/client.ts";
import type { Article, Comment, Profile } from "../api/client.ts";
import { A, ArticleMeta, ErrorList, profileHref, toggleFavorite, useAuth } from "../app.tsx";
import { avatarOf, formatDate } from "../format.ts";
import { Markdown } from "../markdown.tsx";

/** Follows or unfollows; resolves with the changed profile. */
export async function toggleFollow(profile: Profile): Promise<Profile | undefined> {
  const path = { username: profile.username };
  const answer = (profile.following ? await api.delete("/profiles/{username}/follow", { path }) : await api.post("/profiles/{username}/follow", { path })) as { profile?: Profile } | undefined;
  return answer?.profile;
}

function Actions(props: { readonly article: Article; readonly onError: (messages: string[]) => void; readonly onChanged: (article: Article) => void }): ReactNode {
  const state = useAuth();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const article = props.article;
  const author = article.author;
  const [pending, setPending] = useState(false);
  const setArticle = (changed: Article): void => {
    props.onChanged(changed);
    void queries.invalidateQueries({ queryKey: ["articles"] });
  };
  const signedIn = (): boolean => {
    if (state.status !== "authenticated") {
      void navigate({ to: "/login" });
      return false;
    }
    return true;
  };
  if (state.user !== null && state.user.username === author.username) {
    return (
      <span>
        <A href={`/editor/${encodeURIComponent(article.slug)}`} className="btn btn-sm btn-outline-secondary">
          <i className="ion-edit"></i> Edit Article
        </A>
        &nbsp;&nbsp;
        <button
          type="button"
          className="btn btn-sm btn-outline-danger"
          disabled={pending}
          onClick={() => {
            setPending(true);
            api.delete("/articles/{slug}", { path: { slug: article.slug } }).then(
              () => {
                queries.removeQueries({ queryKey: ["article", article.slug] });
                void queries.invalidateQueries({ queryKey: ["articles"] });
                void queries.invalidateQueries({ queryKey: ["tags"] });
                void navigate({ to: "/" });
              },
              (error: unknown) => {
                setPending(false);
                props.onError(messagesOf(error));
              },
            );
          }}
        >
          <i className="ion-trash-a"></i> Delete Article
        </button>
      </span>
    );
  }
  return (
    <span>
      <button
        type="button"
        className={`btn btn-sm ${author.following ? "btn-secondary" : "btn-outline-secondary"}`}
        disabled={pending}
        onClick={() => {
          if (!signedIn()) {
            return;
          }
          setPending(true);
          toggleFollow(author).then(
            (profile) => {
              setPending(false);
              if (profile !== undefined) {
                setArticle({ ...article, author: profile });
              }
            },
            (error: unknown) => {
              setPending(false);
              props.onError(messagesOf(error));
            },
          );
        }}
      >
        <i className="ion-plus-round"></i>
        &nbsp; {author.following ? "Unfollow" : "Follow"} {author.username}
      </button>
      &nbsp;&nbsp;
      <button
        type="button"
        className={`btn btn-sm ${article.favorited ? "btn-primary" : "btn-outline-primary"}`}
        disabled={pending}
        onClick={() => {
          if (!signedIn()) {
            return;
          }
          setPending(true);
          toggleFavorite(article).then(
            (changed) => {
              setPending(false);
              if (changed !== undefined) {
                setArticle(changed);
              }
            },
            (error: unknown) => {
              setPending(false);
              props.onError(messagesOf(error));
            },
          );
        }}
      >
        <i className="ion-heart"></i>
        &nbsp; {article.favorited ? "Unfavorite Article" : "Favorite Article"} <span className="counter">({article.favoritesCount})</span>
      </button>
    </span>
  );
}

function Comments(props: { readonly slug: string }): ReactNode {
  const state = useAuth();
  const queries = useQueryClient();
  const [text, setText] = useState("");
  const [errors, setErrors] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const key = ["comments", props.slug, state.user?.username ?? ""];
  const comments = useQuery({
    queryKey: key,
    queryFn: async () => ((await api.get("/articles/{slug}/comments", { path: { slug: props.slug } })) as { comments?: Comment[] } | undefined)?.comments ?? [],
  });
  const reload = (): Promise<void> => queries.invalidateQueries({ queryKey: ["comments", props.slug] });
  return (
    <div className="row">
      <div className="col-xs-12 col-md-8 offset-md-2">
        <ErrorList messages={errors} />
        {state.status === "authenticated" && state.user !== null ? (
          <form
            className="card comment-form"
            onSubmit={(event) => {
              event.preventDefault();
              setPending(true);
              setErrors([]);
              api.post("/articles/{slug}/comments", { path: { slug: props.slug }, body: { comment: { body: text } } }).then(
                () => {
                  setPending(false);
                  setText("");
                  void reload();
                },
                (error: unknown) => {
                  setPending(false);
                  setErrors(messagesOf(error));
                },
              );
            }}
          >
            <div className="card-block">
              <textarea className="form-control" name="comment" placeholder="Write a comment..." rows={3} value={text} onChange={(e) => setText(e.target.value)}></textarea>
            </div>
            <div className="card-footer">
              <img src={avatarOf(state.user.image)} className="comment-author-img" alt="" />
              <button className="btn btn-sm btn-primary" type="submit" disabled={pending}>
                Post Comment
              </button>
            </div>
          </form>
        ) : state.status === "unauthenticated" ? (
          <p>
            <A href={`/login?redirect=${encodeURIComponent(`/article/${props.slug}`)}`}>Sign in</A> or <A href={`/register?redirect=${encodeURIComponent(`/article/${props.slug}`)}`}>sign up</A> to add comments on this article.
          </p>
        ) : null}
        {comments.isError ? <ErrorList messages={messagesOf(comments.error)} /> : null}
        {(comments.data ?? []).map((comment) => (
          <div className="card" key={comment.id}>
            <div className="card-block">
              <p className="card-text">{comment.body}</p>
            </div>
            <div className="card-footer">
              <A href={profileHref(comment.author.username)} className="comment-author">
                <img src={avatarOf(comment.author.image)} className="comment-author-img" alt="" />
              </A>
              &nbsp;
              <A href={profileHref(comment.author.username)} className="comment-author">
                {comment.author.username}
              </A>
              <span className="date-posted">{formatDate(comment.createdAt)}</span>
              {state.user !== null && state.user.username === comment.author.username ? (
                <span
                  className="mod-options"
                  onClick={() => {
                    setErrors([]);
                    api.delete("/articles/{slug}/comments/{id}", { path: { slug: props.slug, id: comment.id } }).then(
                      () => {
                        // Any 2xx is a success: the comment is gone (no refetch, which could race the deletion).
                        queries.setQueryData<Comment[]>(key, (old) => (old ?? []).filter((c) => c.id !== comment.id));
                      },
                      (error: unknown) => setErrors(messagesOf(error)),
                    );
                  }}
                >
                  <i className="ion-trash-a" role="button" aria-label="Delete comment"></i>
                </span>
              ) : null}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

export function ArticlePage(props: { readonly slug: string }): ReactNode {
  const state = useAuth();
  const [errors, setErrors] = useState<string[]>([]);
  const queries = useQueryClient();
  const key = ["article", props.slug, state.user?.username ?? ""];
  const onChanged = (changed: Article): void => {
    queries.setQueryData(key, changed);
  };
  const result = useQuery({
    queryKey: key,
    queryFn: async () => ((await api.get("/articles/{slug}", { path: { slug: props.slug } })) as { article?: Article } | undefined)?.article ?? null,
  });
  const article = result.data;
  if (article === undefined || article === null) {
    const missing = result.error instanceof ApiError && result.error.status === 404;
    return (
      <div className="article-page">
        <div className="banner">
          <div className="container">
            <h1>{result.isPending ? "Loading article..." : missing ? "Article not found" : "The article could not be loaded"}</h1>
          </div>
        </div>
        <div className="container page">{result.isError && !missing ? <ErrorList messages={messagesOf(result.error)} /> : null}</div>
      </div>
    );
  }
  return (
    <div className="article-page">
      <div className="banner">
        <div className="container">
          <h1>{article.title}</h1>
          <ArticleMeta article={article}>
            <Actions article={article} onError={setErrors} onChanged={onChanged} />
          </ArticleMeta>
        </div>
      </div>
      <div className="container page">
        <ErrorList messages={errors} />
        <div className="row article-content">
          <div className="col-md-12">
            <Markdown source={article.body} />
            <ul className="tag-list">
              {article.tagList.map((tag) => (
                <li key={tag} className="tag-default tag-pill tag-outline">
                  {tag}
                </li>
              ))}
            </ul>
          </div>
        </div>
        <hr />
        <div className="article-actions">
          <ArticleMeta article={article}>
            <Actions article={article} onError={setErrors} onChanged={onChanged} />
          </ArticleMeta>
        </div>
        <Comments slug={article.slug} />
      </div>
    </div>
  );
}
