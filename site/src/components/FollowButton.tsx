import { useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { useState, type ReactNode } from "react";
import { errorMessages, type Profile } from "../api";
import { useClient, useSessionState } from "../hooks";

/** "Follow <name>" / "Unfollow <name>"; the state changes only when the API says so (a refused or failed call leaves it). A visitor is sent to sign in. */
export function FollowButton(props: { readonly profile: Profile; readonly onError?: (messages: string[]) => void; readonly onChanged?: (profile: Profile) => void }): ReactNode {
  const { state } = useSessionState();
  const client = useClient();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const [busy, setBusy] = useState(false);
  const { profile } = props;
  const click = async (): Promise<void> => {
    if (state !== "authenticated") {
      await navigate({ to: "/login" });
      return;
    }
    setBusy(true);
    try {
      const path = { username: profile.username };
      const answer = (profile.following ? await client.delete("/profiles/{username}/follow", { path }) : await client.post("/profiles/{username}/follow", { path })) as
        | { profile?: Profile }
        | undefined;
      if (answer?.profile && typeof answer.profile.following === "boolean") {
        props.onChanged?.(answer.profile);
      }
      props.onError?.([]);
      void queries.invalidateQueries({ queryKey: ["articles"] });
    } catch (error) {
      props.onError?.(errorMessages(error));
    } finally {
      setBusy(false);
    }
  };
  return (
    <button type="button" className={`btn btn-sm action-btn ${profile.following ? "btn-secondary" : "btn-outline-secondary"}`} disabled={busy} onClick={() => void click()}>
      <i className="ion-plus-round"></i>
      &nbsp; {profile.following ? "Unfollow" : "Follow"} {profile.username}
    </button>
  );
}
