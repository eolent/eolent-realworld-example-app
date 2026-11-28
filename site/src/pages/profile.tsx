import { useState } from "react";
import type { ReactNode } from "react";
import { ApiError } from "@eolent/api-client";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { api, messagesOf } from "../api/client.ts";
import type { Profile } from "../api/client.ts";
import { A, ArticleList, ErrorList, profileHref, useAuth } from "../app.tsx";
import { avatarOf, textOf } from "../format.ts";
import { toggleFollow } from "./article.tsx";

/** A profile (/profile/:username) with its articles, or the articles it favorited (/profile/:username/favorites). */
export function ProfilePage(props: { readonly username: string; readonly favorites: boolean; readonly page: number }): ReactNode {
  const state = useAuth();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const [errors, setErrors] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const key = ["profile", props.username, state.user?.username ?? ""];
  const result = useQuery({
    queryKey: key,
    queryFn: async () => ((await api.get("/profiles/{username}", { path: { username: props.username } })) as { profile?: Profile } | undefined)?.profile ?? null,
  });
  const profile = result.data;
  const own = state.user !== null && profile !== undefined && profile !== null && state.user.username === profile.username;
  const base = profileHref(props.username) + (props.favorites ? "/favorites" : "");
  if (profile === undefined || profile === null) {
    // Loading or failed: the page, without the user's block (it has nobody to show).
    const missing = result.error instanceof ApiError && result.error.status === 404;
    return (
      <div className="profile-page">
        <div className="container page">
          {result.isPending ? <p>Loading profile...</p> : <ErrorList messages={missing ? [`The profile ${props.username} does not exist.`] : messagesOf(result.error)} />}
        </div>
      </div>
    );
  }
  return (
    <div className="profile-page">
      <div className="user-info">
        <div className="container">
          <div className="row">
            <div className="col-xs-12 col-md-10 offset-md-1">
              {(
                <>
                  <img src={avatarOf(profile.image)} className="user-img" alt={profile.username} />
                  <h4>{profile.username}</h4>
                  <p>{textOf(profile.bio)}</p>
                  <ErrorList messages={errors} />
                  {own ? (
                    <A href="/settings" className="btn btn-sm btn-outline-secondary action-btn">
                      <i className="ion-gear-a"></i>
                      &nbsp; Edit Profile Settings
                    </A>
                  ) : (
                    <button
                      type="button"
                      className={`btn btn-sm action-btn ${profile.following ? "btn-secondary" : "btn-outline-secondary"}`}
                      disabled={pending}
                      onClick={() => {
                        if (state.status !== "authenticated") {
                          void navigate({ to: "/login" });
                          return;
                        }
                        setPending(true);
                        setErrors([]);
                        toggleFollow(profile).then(
                          (changed) => {
                            setPending(false);
                            if (changed !== undefined) {
                              queries.setQueryData(key, changed);
                              void queries.invalidateQueries({ queryKey: ["articles"] });
                            }
                          },
                          (error: unknown) => {
                            setPending(false);
                            setErrors(messagesOf(error));
                          },
                        );
                      }}
                    >
                      <i className="ion-plus-round"></i>
                      &nbsp; {profile.following ? "Unfollow" : "Follow"} {profile.username}
                    </button>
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
                  <A href={profileHref(props.username)} className={props.favorites ? "nav-link" : "nav-link active"}>
                    My Articles
                  </A>
                </li>
                <li className="nav-item">
                  <A href={`${profileHref(props.username)}/favorites`} className={props.favorites ? "nav-link active" : "nav-link"}>
                    Favorited Articles
                  </A>
                </li>
              </ul>
            </div>
            {(
              <ArticleList
                key={base}
                list={props.favorites ? { kind: "favorited", value: props.username } : { kind: "author", value: props.username }}
                page={props.page}
                hrefOf={(page) => (page <= 1 ? base : `${base}?page=${page}`)}
              />
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
