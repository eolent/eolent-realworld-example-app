import { Link, useNavigate } from "@tanstack/react-router";
import { useState, type FormEvent, type ReactNode } from "react";
import { errorMessages } from "../api";
import { ErrorList } from "../components/ErrorList";
import { useSiteSession } from "../hooks";

/** The sign-in page (`/login`) or the registration page (`/register`); both go to the home page (or to `redirect`, a path of this site that the router has checked) when they succeed and show the API's errors otherwise. */
export function AuthPage(props: { readonly mode: "login" | "register"; readonly redirect?: string | undefined }): ReactNode {
  const session = useSiteSession();
  const navigate = useNavigate();
  const [username, setUsername] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [errors, setErrors] = useState<string[] | null>(null);
  const [busy, setBusy] = useState(false);
  const register = props.mode === "register";

  const submit = async (event: FormEvent<HTMLFormElement>): Promise<void> => {
    event.preventDefault();
    setBusy(true);
    setErrors(null);
    try {
      if (register) {
        await session.register(username, email, password);
      } else {
        await session.login(email, password);
      }
      await navigate({ to: props.redirect ?? "/" });
    } catch (error) {
      setErrors(errorMessages(error));
      setBusy(false);
    }
  };

  return (
    <div className="auth-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-6 offset-md-3 col-xs-12">
            <h1 className="text-xs-center">{register ? "Sign up" : "Sign in"}</h1>
            <p className="text-xs-center">{register ? <Link to="/login">Have an account?</Link> : <Link to="/register">Need an account?</Link>}</p>
            <ErrorList messages={errors} />
            <form onSubmit={(event) => void submit(event)}>
              <fieldset disabled={busy}>
                {register ? (
                  <fieldset className="form-group">
                    <input className="form-control form-control-lg" type="text" name="username" placeholder="Username" autoComplete="username" required value={username} onChange={(e) => setUsername(e.target.value)} />
                  </fieldset>
                ) : null}
                <fieldset className="form-group">
                  <input className="form-control form-control-lg" type="email" name="email" placeholder="Email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
                </fieldset>
                <fieldset className="form-group">
                  <input
                    className="form-control form-control-lg"
                    type="password"
                    name="password"
                    placeholder="Password"
                    autoComplete={register ? "new-password" : "current-password"}
                    required
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                  />
                </fieldset>
                <button className="btn btn-lg btn-primary pull-xs-right" type="submit">
                  {register ? "Sign up" : "Sign in"}
                </button>
              </fieldset>
            </form>
          </div>
        </div>
      </div>
    </div>
  );
}
