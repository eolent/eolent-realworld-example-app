import { useState } from "react";
import type { FormEvent, ReactNode } from "react";
import { useNavigate } from "@tanstack/react-router";
import { api, messagesOf } from "../api/client.ts";
import type { User } from "../api/client.ts";
import { A, ErrorList, auth } from "../app.tsx";

/** Sign in (/login) and sign up (/register): the same form, with a username field for the second. */
/** Where to go after signing in: the `redirect` of the address when it is a path of this site, otherwise the home page. */
export function redirectOf(search: string): string {
  const target = new URLSearchParams(search).get("redirect") ?? "";
  return target.startsWith("/") && !target.startsWith("//") ? target : "/";
}

export function AccountForm(props: { readonly mode: "login" | "register" }): ReactNode {
  const navigate = useNavigate();
  const [username, setUsername] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [errors, setErrors] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const register = props.mode === "register";
  const submit = (event: FormEvent): void => {
    event.preventDefault();
    setPending(true);
    setErrors([]);
    const call = register ? api.post("/users", { body: { user: { username, email, password } } }) : api.post("/users/login", { body: { user: { email, password } } });
    call.then(
      (answer) => {
        const user = (answer as { user?: User } | undefined)?.user;
        setPending(false);
        if (user === undefined) {
          setErrors(["The server sent an answer that could not be read."]);
          return;
        }
        auth.signedIn(user);
        void navigate({ href: redirectOf(window.location.search) });
      },
      (error: unknown) => {
        setPending(false);
        setErrors(messagesOf(error));
      },
    );
  };
  return (
    <div className="auth-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-6 offset-md-3 col-xs-12">
            <h1 className="text-xs-center">{register ? "Sign up" : "Sign in"}</h1>
            <p className="text-xs-center">{register ? <A href="/login">Have an account?</A> : <A href="/register">Need an account?</A>}</p>
            <ErrorList messages={errors} />
            <form onSubmit={submit}>
              {register ? (
                <fieldset className="form-group">
                  <input className="form-control form-control-lg" type="text" name="username" placeholder="Username" autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} />
                </fieldset>
              ) : null}
              <fieldset className="form-group">
                <input className="form-control form-control-lg" type="text" name="email" placeholder="Email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} />
              </fieldset>
              <fieldset className="form-group">
                <input className="form-control form-control-lg" type="password" name="password" placeholder="Password" autoComplete={register ? "new-password" : "current-password"} value={password} onChange={(e) => setPassword(e.target.value)} />
              </fieldset>
              <button className="btn btn-lg btn-primary pull-xs-right" type="submit" disabled={pending}>
                {register ? "Sign up" : "Sign in"}
              </button>
            </form>
          </div>
        </div>
      </div>
    </div>
  );
}
