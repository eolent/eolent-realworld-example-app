import { useEffect, useState } from "react";
import type { FormEvent, ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { api, messagesOf } from "../api/client.ts";
import type { User } from "../api/client.ts";
import { ErrorList, auth, profileHref, useRequireAuth } from "../app.tsx";
import { textOf } from "../format.ts";

export function Settings(): ReactNode {
  const state = useRequireAuth();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const user = state.user;
  const [image, setImage] = useState("");
  const [username, setUsername] = useState("");
  const [bio, setBio] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [errors, setErrors] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  useEffect(() => {
    if (user !== null) {
      setImage(textOf(user.image));
      setUsername(user.username);
      setBio(textOf(user.bio));
      setEmail(user.email);
    }
  }, [user]);
  if (state.status !== "authenticated" || user === null) {
    return (
      <div className="settings-page">
        <div className="container page">{state.status === "unavailable" ? "Your settings cannot be loaded while the server is unreachable." : "Loading..."}</div>
      </div>
    );
  }
  const submit = (event: FormEvent): void => {
    event.preventDefault();
    setPending(true);
    setErrors([]);
    const change = { image, username, bio, email, ...(password.length > 0 ? { password } : {}) };
    api.put("/user", { body: { user: change } }).then(
      (answer) => {
        setPending(false);
        const updated = (answer as { user?: User } | undefined)?.user;
        if (updated === undefined) {
          setErrors(["The server sent an answer that could not be read."]);
          return;
        }
        auth.signedIn(updated);
        void queries.invalidateQueries();
        void navigate({ href: profileHref(updated.username) });
      },
      (error: unknown) => {
        setPending(false);
        setErrors(messagesOf(error));
      },
    );
  };
  return (
    <div className="settings-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-6 offset-md-3 col-xs-12">
            <h1 className="text-xs-center">Your Settings</h1>
            <ErrorList messages={errors} />
            <form onSubmit={submit}>
              <fieldset disabled={pending}>
                <fieldset className="form-group">
                  <input className="form-control" type="text" name="image" placeholder="URL of profile picture" value={image} onChange={(e) => setImage(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <input className="form-control form-control-lg" type="text" name="username" placeholder="Your Name" value={username} onChange={(e) => setUsername(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <textarea className="form-control form-control-lg" rows={8} name="bio" placeholder="Short bio about you" value={bio} onChange={(e) => setBio(e.target.value)}></textarea>
                </fieldset>
                <fieldset className="form-group">
                  <input className="form-control form-control-lg" type="text" name="email" placeholder="Email" value={email} onChange={(e) => setEmail(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <input className="form-control form-control-lg" type="password" name="password" placeholder="New Password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
                </fieldset>
                <button className="btn btn-lg btn-primary pull-xs-right" type="submit">
                  Update Settings
                </button>
              </fieldset>
            </form>
            <hr />
            <button
              className="btn btn-outline-danger"
              type="button"
              onClick={() => {
                // Leave the page first: it sends an anonymous visitor to /login, and the sign-out must end on the home page.
                void navigate({ to: "/" }).then(() => {
                  void auth.signOut();
                  queries.clear();
                });
              }}
            >
              Or click here to logout.
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
