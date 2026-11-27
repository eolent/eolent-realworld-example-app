import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { useState, type FormEvent, type KeyboardEvent, type ReactNode } from "react";
import { errorMessages, type Article } from "../api";
import { ErrorList } from "../components/ErrorList";
import { useClient } from "../hooks";
import { RequireUser } from "./RequireUser";

/** Adds a tag to a list: trimmed, not blank, not twice; the order is the order of entry. */
export function addTag(tags: readonly string[], entry: string): string[] {
  const tag = entry.trim();
  return tag === "" || tags.includes(tag) ? [...tags] : [...tags, tag];
}

function EditorForm(props: { readonly article?: Article }): ReactNode {
  const client = useClient();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const [title, setTitle] = useState(props.article?.title ?? "");
  const [description, setDescription] = useState(props.article?.description ?? "");
  const [body, setBody] = useState(props.article?.body ?? "");
  const [tagEntry, setTagEntry] = useState("");
  const [tags, setTags] = useState<string[]>(props.article?.tagList ?? []);
  const [errors, setErrors] = useState<string[] | null>(null);
  const [busy, setBusy] = useState(false);

  const onTagKey = (event: KeyboardEvent<HTMLInputElement>): void => {
    if (event.key === "Enter" || event.key === ",") {
      event.preventDefault();
      setTags((current) => addTag(current, tagEntry));
      setTagEntry("");
    }
  };
  const submit = async (event: FormEvent<HTMLFormElement>): Promise<void> => {
    event.preventDefault();
    setBusy(true);
    setErrors(null);
    const tagList = addTag(tags, tagEntry);
    try {
      const answer = props.article
        ? await client.put("/articles/{slug}", { path: { slug: props.article.slug }, body: { article: { title, description, body, tagList } } })
        : await client.post("/articles", { body: { article: { title, description, body, tagList } } });
      const slug = (answer as { article?: { slug?: unknown } } | undefined)?.article?.slug;
      if (typeof slug !== "string") {
        throw new Error("The server sent an answer the site cannot read.");
      }
      await queries.invalidateQueries({ queryKey: ["articles"] });
      await queries.invalidateQueries({ queryKey: ["tags"] });
      queries.removeQueries({ queryKey: ["article", slug] });
      await navigate({ to: "/article/$slug", params: { slug } });
    } catch (error) {
      setErrors(error instanceof Error && error.message.startsWith("The server sent") ? [error.message] : errorMessages(error));
      setBusy(false);
    }
  };

  return (
    <div className="editor-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-10 offset-md-1 col-xs-12">
            <ErrorList messages={errors} />
            <form onSubmit={(event) => void submit(event)}>
              <fieldset disabled={busy}>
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
                  <input type="text" className="form-control" name="tags" placeholder="Enter tags" value={tagEntry} onChange={(e) => setTagEntry(e.target.value)} onKeyDown={onTagKey} />
                  <div className="tag-list">
                    {tags.map((tag) => (
                      <span key={tag} className="tag-default tag-pill">
                        <i className="ion-close-round" role="button" aria-label={`Remove ${tag}`} onClick={() => setTags((current) => current.filter((t) => t !== tag))}></i> {tag}
                      </span>
                    ))}
                  </div>
                </fieldset>
                <button className="btn btn-lg pull-xs-right btn-primary" type="submit">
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

function EditExisting(props: { readonly slug: string }): ReactNode {
  const client = useClient();
  const article = useQuery({
    queryKey: ["article", props.slug, "edit"],
    queryFn: async ({ signal }) => {
      const answer = (await client.get("/articles/{slug}", { path: { slug: props.slug }, signal })) as { article?: Article } | undefined;
      if (!answer?.article || typeof answer.article.title !== "string") {
        throw new Error("The article could not be read.");
      }
      return answer.article;
    },
    gcTime: 0,
  });
  if (article.isPending) {
    return (
      <div className="editor-page">
        <div className="container page">Loading the article...</div>
      </div>
    );
  }
  if (article.isError) {
    return (
      <div className="editor-page">
        <div className="container page">
          <ErrorList messages={errorMessages(article.error)} />
        </div>
      </div>
    );
  }
  return <EditorForm article={article.data} />;
}

/** The editor: a new article (`/editor`) or a change of one (`/editor/:slug`). */
export function EditorPage(props: { readonly slug?: string }): ReactNode {
  return <RequireUser>{() => (props.slug ? <EditExisting key={props.slug} slug={props.slug} /> : <EditorForm key="new" />)}</RequireUser>;
}
