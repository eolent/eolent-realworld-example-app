import { Link, Outlet, useRouterState } from "@tanstack/react-router";
import type { ReactNode } from "react";
import { avatarOf } from "../format";
import { useSessionState, useSiteSession } from "../hooks";

const nav = (active: boolean): string => (active ? "nav-link active" : "nav-link");

function Header(): ReactNode {
  const { state, user } = useSessionState();
  const session = useSiteSession();
  const path = useRouterState({ select: (s) => s.location.pathname });
  return (
    <nav className="navbar navbar-light">
      <div className="container">
        <Link className="navbar-brand" to="/">
          conduit
        </Link>
        <ul className="nav navbar-nav pull-xs-right">
          <li className="nav-item">
            <Link activeProps={{}} className={nav(path === "/")} to="/">
              Home
            </Link>
          </li>
          {state === "authenticated" && user ? (
            <>
              <li className="nav-item">
                <Link activeProps={{}} className={nav(path === "/editor")} to="/editor">
                  <i className="ion-compose"></i>&nbsp;New Article
                </Link>
              </li>
              <li className="nav-item">
                <Link activeProps={{}} className={nav(path === "/settings")} to="/settings">
                  <i className="ion-gear-a"></i>&nbsp;Settings
                </Link>
              </li>
              <li className="nav-item">
                <Link activeProps={{}} className={nav(path === `/profile/${user.username}`)} to="/profile/$username" params={{ username: user.username }}>
                  <img src={avatarOf(user.image)} className="user-pic" alt="" />
                  {user.username}
                </Link>
              </li>
            </>
          ) : state === "loading" ? null : (
            <>
              {state === "unavailable" ? (
                <li className="nav-item">
                  <span className="nav-link" role="status">
                    Connecting…{" "}
                    <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => void session.start()}>
                      Retry
                    </button>
                  </span>
                </li>
              ) : null}
              <li className="nav-item">
                <Link activeProps={{}} className={nav(path === "/login")} to="/login">
                  Sign in
                </Link>
              </li>
              <li className="nav-item">
                <Link activeProps={{}} className={nav(path === "/register")} to="/register">
                  Sign up
                </Link>
              </li>
            </>
          )}
        </ul>
      </div>
    </nav>
  );
}

function Footer(): ReactNode {
  return (
    <footer>
      <div className="container">
        <Link to="/" className="logo-font">
          conduit
        </Link>
        <span className="attribution">An interactive learning project. Code &amp; design licensed under MIT.</span>
      </div>
    </footer>
  );
}

export function Layout(): ReactNode {
  return (
    <>
      <Header />
      <Outlet />
      <Footer />
    </>
  );
}

export function NotFound(): ReactNode {
  return (
    <div className="container page">
      <div className="row">
        <div className="col-xs-12 text-xs-center">
          <h1>Page not found</h1>
          <p>
            There is nothing here. <Link to="/">Back to the home page</Link>
          </p>
        </div>
      </div>
    </div>
  );
}
