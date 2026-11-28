import { useEffect, useState } from "react";
import type { ReactNode } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { api, messagesOf } from "../api/client.ts";
import type { Article } from "../api/client.ts";
import { ErrorList, articleHref, useRequireAuth } from "../app.tsx";

/** A new article (/editor) or a change of one (/editor/:slug). */
export function Editor(props: { readonly slug: string | undefined }): ReactNode {
  const state = useRequireAuth();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const slug = props.slug;
  const existing = useQuery({
    queryKey: ["article", slug],
    queryFn: async () => ((await api.get("/articles/{slug}", { path: { slug: slug ?? "" } })) as { article?: Article } | undefined)?.article ?? null,
    enabled: slug !== undefined,
  });
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [body, setBody] = useState("");
  const [tag, setTag] = useState("");
  const [tags, setTags] = useState<string[]>([]);
  const [errors, setErrors] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const loaded = existing.data;
  useEffect(() => {
    if (loaded) {
      setTitle(loaded.title);
      setDescription(loaded.description);
      setBody(loaded.body);
      setTags([...loaded.tagList]);
    }
  }, [loaded]);
  if (state.status === "unauthenticated") {
    return null;
  }
  const addTag = (): void => {
    const text = tag.trim();
    if (text.length > 0 && !tags.includes(text)) {
      setTags([...tags, text]);
    }
    setTag("");
  };
  const publish = (): void => {
    setPending(true);
    setErrors([]);
    const article = { title, description, body, tagList: tags };
    const call = slug === undefined ? api.post("/articles", { body: { article } }) : api.put("/articles/{slug}", { path: { slug }, body: { article } });
    call.then(
      (answer) => {
        setPending(false);
        const saved = (answer as { article?: Article } | undefined)?.article;
        if (saved === undefined) {
          setErrors(["The server sent an answer that could not be read."]);
          return;
        }
        void queries.invalidateQueries();
        void navigate({ href: articleHref(saved.slug) });
      },
      (error: unknown) => {
        setPending(false);
        setErrors(messagesOf(error));
      },
    );
  };
  return (
    <div className="editor-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-10 offset-md-1 col-xs-12">
            {existing.isError ? <ErrorList messages={messagesOf(existing.error)} /> : null}
            <ErrorList messages={errors} />
            <form
              onSubmit={(event) => {
                event.preventDefault();
              }}
            >
              <fieldset disabled={pending}>
                <fieldset className="form-group">
                  <input type="text" className="form-control form-control-lg" name="title" placeholder="Article Title" value={title} onChange={(e) => setTitle(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <input type="text" className="form-control" name="description" placeholder="What's this article about?" value={description} onChange={(e) => setDescription(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <textarea className="form-control" rows={8} name="body" placeholder="Write your article (in markdown)" value={body} onChange={(e) => setBody(e.target.value)}></textarea>
                </fieldset>
                <fieldset className="form-group">
                  <input
                    type="text"
                    className="form-control"
                    name="tags"
                    placeholder="Enter tags"
                    value={tag}
                    onChange={(e) => setTag(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === ",") {
                        e.preventDefault();
                        addTag();
                      }
                    }}
                    onBlur={addTag}
                  />
                  <div className="tag-list">
                    {tags.map((t) => (
                      <span key={t} className="tag-default tag-pill">
                        <i className="ion-close-round" role="button" aria-label={`Remove ${t}`} onClick={() => setTags(tags.filter((x) => x !== t))}></i> {t}
                      </span>
                    ))}
                  </div>
                </fieldset>
                <button className="btn btn-lg pull-xs-right btn-primary" type="button" onClick={publish}>
                  Publish Article
                </button>
              </fieldset>
            </form>
          </div>
        </div>
      </div>
    </div>
  );
}
