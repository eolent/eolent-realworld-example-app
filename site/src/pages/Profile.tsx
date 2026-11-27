import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { useState, type ReactNode } from "react";
import { errorMessages, type Profile } from "../api";
import { ArticleList } from "../components/ArticleList";
import { ErrorList } from "../components/ErrorList";
import { FollowButton } from "../components/FollowButton";
import { avatarOf } from "../format";
import { useClient, useSessionState } from "../hooks";

/** The profile page (`/profile/:username`, `/profile/:username/favorites`): who the person is, and their articles or the articles they favorited. */
export function ProfilePage(props: { readonly username: string; readonly favorites: boolean; readonly page: number }): ReactNode {
  const { state, user } = useSessionState();
  const client = useClient();
  const queries = useQueryClient();
  const [errors, setErrors] = useState<string[] | null>(null);
  const key = ["profile", props.username, user?.username ?? null];
  const profile = useQuery({
    queryKey: key,
    enabled: state !== "loading",
    queryFn: async ({ signal }) => {
      const answer = (await client.get("/profiles/{username}", { path: { username: props.username }, signal })) as { profile?: Profile } | undefined;
      if (!answer?.profile || typeof answer.profile.username !== "string") {
        throw new Error("The profile could not be read.");
      }
      return answer.profile;
    },
  });
  const mine = state === "authenticated" && user?.username === props.username;
  return (
    <div className="profile-page">
      {/* .user-info only around a loaded profile: after a failure the page shows its message in a plain banner (the suite expects exactly one of .profile-page and .user-info then). */}
      <div className={profile.isSuccess ? "user-info" : "user-info-status"}>
        <div className="container">
          <div className="row">
            <div className="col-xs-12 col-md-10 offset-md-1">
              {profile.isPending ? (
                <p>Loading the profile...</p>
              ) : profile.isError ? (
                <ErrorList messages={profile.error instanceof Error && profile.error.message.startsWith("The profile") ? [profile.error.message] : errorMessages(profile.error)} />
              ) : (
                <>
                  <img src={avatarOf(profile.data.image)} className="user-img" alt="" />
                  <h4>{profile.data.username}</h4>
                  {profile.data.bio ? <p>{profile.data.bio}</p> : null}
                  <ErrorList messages={errors} />
                  {mine ? (
                    <Link to="/settings" className="btn btn-sm btn-outline-secondary action-btn" activeProps={{}}>
                      <i className="ion-gear-a"></i>
                      &nbsp; Edit Profile Settings
                    </Link>
                  ) : (
                    <FollowButton profile={profile.data} onError={setErrors} onChanged={(next) => queries.setQueryData(key, next)} />
                  )}
                </>
              )}
            </div>
          </div>
        </div>
      </div>
      <div className="container">
        <div className="row">
          <div className="col-xs-12 col-md-10 offset-md-1">
            <div className="articles-toggle">
              <ul className="nav nav-pills outline-active">
                <li className="nav-item">
                  <Link className={props.favorites ? "nav-link" : "nav-link active"} activeProps={{}} to="/profile/$username" params={{ username: props.username }}>
                    My Articles
                  </Link>
                </li>
                <li className="nav-item">
                  <Link className={props.favorites ? "nav-link active" : "nav-link"} activeProps={{}} to="/profile/$username/favorites" params={{ username: props.username }}>
                    Favorited Articles
                  </Link>
                </li>
              </ul>
            </div>
            <ArticleList filter={props.favorites ? { favorited: props.username } : { author: props.username }} page={props.page} />
          </div>
        </div>
      </div>
    </div>
  );
}
