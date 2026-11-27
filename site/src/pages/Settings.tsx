import { useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { useState, type FormEvent, type ReactNode } from "react";
import { errorMessages, type User } from "../api";
import { ErrorList } from "../components/ErrorList";
import { useSiteSession } from "../hooks";
import type { UserChanges } from "../session";
import { RequireUser } from "./RequireUser";

function SettingsForm(props: { readonly user: User }): ReactNode {
  const session = useSiteSession();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const [image, setImage] = useState(props.user.image ?? "");
  const [username, setUsername] = useState(props.user.username);
  const [bio, setBio] = useState(props.user.bio ?? "");
  const [email, setEmail] = useState(props.user.email);
  const [password, setPassword] = useState("");
  const [errors, setErrors] = useState<string[] | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (event: FormEvent<HTMLFormElement>): Promise<void> => {
    event.preventDefault();
    setBusy(true);
    setErrors(null);
    const changes: UserChanges = { image: image.trim() === "" ? null : image, username, bio: bio === "" ? null : bio, email, ...(password !== "" ? { password } : {}) };
    try {
      const user = await session.update(changes);
      await queries.invalidateQueries();
      await navigate({ to: "/profile/$username", params: { username: user.username } });
    } catch (error) {
      setErrors(errorMessages(error));
      setBusy(false);
    }
  };
  const logout = async (): Promise<void> => {
    await session.signOut();
    queries.clear();
    await navigate({ to: "/" });
  };

  return (
    <div className="settings-page">
      <div className="container page">
        <div className="row">
          <div className="col-md-6 offset-md-3 col-xs-12">
            <h1 className="text-xs-center">Your Settings</h1>
            <ErrorList messages={errors} />
            <form onSubmit={(event) => void submit(event)}>
              <fieldset disabled={busy}>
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
                  <input className="form-control form-control-lg" type="email" name="email" placeholder="Email" value={email} onChange={(e) => setEmail(e.target.value)} />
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
            <button type="button" className="btn btn-outline-danger" onClick={() => void logout()}>
              Or click here to logout.
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}

export function SettingsPage(): ReactNode {
  return <RequireUser>{(user) => <SettingsForm key={user.username} user={user} />}</RequireUser>;
}
