import { Navigate } from "@tanstack/react-router";
import type { ReactNode } from "react";
import type { User } from "../api";
import { useSessionState } from "../hooks";

/** Renders its children for a signed-in user; a visitor goes to the sign-in page; while the server cannot be reached, says so. */
export function RequireUser(props: { readonly children: (user: User) => ReactNode }): ReactNode {
  const { state, user } = useSessionState();
  if (state === "unauthenticated") {
    return <Navigate to="/login" replace />;
  }
  if (state === "authenticated" && user) {
    return <>{props.children(user)}</>;
  }
  return (
    <div className="container page">
      <p>{state === "loading" ? "Loading..." : "The server cannot be reached right now; this page needs it."}</p>
    </div>
  );
}
