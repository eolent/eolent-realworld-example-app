import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { useState, type FormEvent, type ReactNode } from "react";
import { errorMessages, type Article, type Comment, type Profile, type User } from "../api";
import { FavoriteButton } from "../components/ArticleList";
import { ErrorList } from "../components/ErrorList";
import { FollowButton } from "../components/FollowButton";
import { avatarOf, formatDate } from "../format";
import { useClient, useSessionState } from "../hooks";
import { Markdown } from "../markdown";

function ArticleMeta(props: {
  readonly article: Article;
  readonly user: User | null;
  readonly onError: (messages: string[]) => void;
  readonly onDeleted: () => void;
  readonly onFollowed: (profile: Profile) => void;
}): ReactNode {
  const { article, user } = props;
  const client = useClient();
  const [busy, setBusy] = useState(false);
  const mine = user !== null && user.username === article.author.username;
  const remove = async (): Promise<void> => {
    setBusy(true);
    try {
      await client.delete("/articles/{slug}", { path: { slug: article.slug } });
      props.onDeleted();
    } catch (error) {
      props.onError(errorMessages(error));
      setBusy(false);
    }
  };
  return (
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
      {mine ? (
        <>
          <Link to="/editor/$slug" params={{ slug: article.slug }} className="btn btn-sm btn-outline-secondary" activeProps={{}}>
            <i className="ion-edit"></i> Edit Article
          </Link>{" "}
          <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => void remove()}>
            <i className="ion-trash-a"></i> Delete Article
          </button>
        </>
      ) : (
        <>
          <FollowButton profile={article.author} onError={props.onError} onChanged={props.onFollowed} />
          &nbsp;&nbsp;
          <FavoriteButton article={article} onError={props.onError}>
            {(favorited, count) => (
              <>
                <i className="ion-heart"></i>&nbsp; {favorited ? "Unfavorite Article" : "Favorite Article"} <span className="counter">({count})</span>
              </>
            )}
          </FavoriteButton>
        </>
      )}
    </div>
  );
}

function CommentCard(props: { readonly comment: Comment; readonly user: User | null; readonly onDelete: (comment: Comment) => void; readonly busy: boolean }): ReactNode {
  const { comment } = props;
  return (
    <div className="card">
      <div className="card-block">
        <p className="card-text">{comment.body}</p>
      </div>
      <div className="card-footer">
        <Link to="/profile/$username" params={{ username: comment.author.username }} className="comment-author">
          <img src={avatarOf(comment.author.image)} className="comment-author-img" alt="" />
        </Link>
        &nbsp;
        <Link to="/profile/$username" params={{ username: comment.author.username }} className="comment-author">
          {comment.author.username}
        </Link>
        <span className="date-posted">{formatDate(comment.createdAt)}</span>
        {props.user && props.user.username === comment.author.username ? (
          <span className="mod-options">
            <i className="ion-trash-a" role="button" aria-label="Delete comment" aria-disabled={props.busy} onClick={() => (props.busy ? undefined : props.onDelete(comment))}></i>
          </span>
        ) : null}
      </div>
    </div>
  );
}

function Comments(props: { readonly slug: string; readonly user: User | null; readonly signedIn: boolean }): ReactNode {
  const client = useClient();
  const queries = useQueryClient();
  const here = `/article/${props.slug}`;
  const [body, setBody] = useState("");
  const [errors, setErrors] = useState<string[] | null>(null);
  const [busy, setBusy] = useState(false);
  const key = ["comments", props.slug, props.user?.username ?? null];
  const comments = useQuery({
    queryKey: key,
    queryFn: async ({ signal }) => {
      const answer = (await client.get("/articles/{slug}/comments", { path: { slug: props.slug }, signal })) as { comments?: unknown } | undefined;
      if (!Array.isArray(answer?.comments)) {
        throw new Error("The comments could not be read.");
      }
      return answer.comments as Comment[];
    },
  });
  const post = async (event: FormEvent<HTMLFormElement>): Promise<void> => {
    event.preventDefault();
    setBusy(true);
    setErrors(null);
    try {
      const answer = (await client.post("/articles/{slug}/comments", { path: { slug: props.slug }, body: { comment: { body } } })) as { comment?: Comment } | undefined;
      const comment = answer?.comment;
      if (comment) {
        queries.setQueryData<Comment[]>(key, (current) => [comment, ...(current ?? []).filter((c) => c.id !== comment.id)]);
      }
      setBody("");
    } catch (error) {
      setErrors(errorMessages(error));
    } finally {
      setBusy(false);
    }
  };
  const remove = async (comment: Comment): Promise<void> => {
    setBusy(true);
    setErrors(null);
    try {
      await client.delete("/articles/{slug}/comments/{id}", { path: { slug: props.slug, id: comment.id } });
      queries.setQueryData<Comment[]>(key, (current) => (current ?? []).filter((c) => c.id !== comment.id));
    } catch (error) {
      setErrors(errorMessages(error));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="row">
      <div className="col-xs-12 col-md-8 offset-md-2">
        <ErrorList messages={errors} />
        {props.signedIn && props.user ? (
          <form className="card comment-form" onSubmit={(event) => void post(event)}>
            <div className="card-block">
              <textarea className="form-control" placeholder="Write a comment..." rows={3} value={body} onChange={(e) => setBody(e.target.value)}></textarea>
            </div>
            <div className="card-footer">
              <img src={avatarOf(props.user.image)} className="comment-author-img" alt="" />
              <button className="btn btn-sm btn-primary" type="submit" disabled={busy}>
                Post Comment
              </button>
            </div>
          </form>
        ) : (
          <p>
            {/* with the way back to this article: the navbar's Sign in stays the page's only link to the bare /login */}
            <Link to="/login" search={{ redirect: here }}>Sign in</Link> or <Link to="/register" search={{ redirect: here }}>sign up</Link> to add comments on this article.
          </p>
        )}
        {comments.isPending ? (
          <div>Loading comments...</div>
        ) : comments.isError ? (
          <ErrorList messages={["The comments could not be loaded."]} />
        ) : (
          comments.data.map((comment) => <CommentCard key={comment.id} comment={comment} user={props.user} busy={busy} onDelete={(c) => void remove(c)} />)
        )}
      </div>
    </div>
  );
}

/** The article page (`/article/:slug`): the article, its body as Markdown (React elements, never HTML), and its comments. */
export function ArticlePage(props: { readonly slug: string }): ReactNode {
  const { state, user } = useSessionState();
  const client = useClient();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const [errors, setErrors] = useState<string[] | null>(null);
  const article = useQuery({
    queryKey: ["article", props.slug, user?.username ?? null],
    enabled: state !== "loading",
    queryFn: async ({ signal }) => {
      const answer = (await client.get("/articles/{slug}", { path: { slug: props.slug }, signal })) as { article?: Article } | undefined;
      if (!answer?.article || typeof answer.article.title !== "string") {
        throw new Error("The article could not be read.");
      }
      return answer.article;
    },
  });
  if (article.isPending || article.isError) {
    return (
      <div className="article-page">
        <div className="container page">
          {article.isError ? (
            <>
              <ErrorList messages={article.error instanceof Error && article.error.message.startsWith("The article") ? [article.error.message] : errorMessages(article.error)} />
              <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void article.refetch()}>
                Try again
              </button>
            </>
          ) : (
            <p>Loading the article...</p>
          )}
        </div>
      </div>
    );
  }
  const data = article.data;
  const signedIn = state === "authenticated";
  const deleted = (): void => {
    void queries.invalidateQueries({ queryKey: ["articles"] });
    void navigate({ to: "/" });
  };
  const followed = (profile: Profile): void => {
    queries.setQueryData<Article>(["article", props.slug, user?.username ?? null], (current) => (current ? { ...current, author: profile } : current));
  };
  return (
    <div className="article-page">
      <div className="banner">
        <div className="container">
          <h1>{data.title}</h1>
          <ArticleMeta article={data} user={signedIn ? user : null} onError={setErrors} onDeleted={deleted} onFollowed={followed} />
        </div>
      </div>
      <div className="container page">
        <ErrorList messages={errors} />
        <div className="row article-content">
          <div className="col-md-12">
            <Markdown source={data.body} />
            <ul className="tag-list">
              {data.tagList.map((tag) => (
                <li key={tag} className="tag-default tag-pill tag-outline">
                  {tag}
                </li>
              ))}
            </ul>
          </div>
        </div>
        <hr />
        <div className="article-actions">
          <ArticleMeta article={data} user={signedIn ? user : null} onError={setErrors} onDeleted={deleted} onFollowed={followed} />
        </div>
        <Comments slug={props.slug} user={signedIn ? user : null} signedIn={signedIn} />
      </div>
    </div>
  );
}

