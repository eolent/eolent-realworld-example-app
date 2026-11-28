import type { ReactNode } from "react";
import { Outlet } from "@tanstack/react-router";
import { A, auth, profileHref, useAuth, usePathname } from "./app.tsx";
import { avatarOf } from "./format.ts";

function Item(props: { readonly href: string; readonly active: boolean; readonly children: ReactNode }): ReactNode {
  return (
    <li className="nav-item">
      <A href={props.href} className={props.active ? "nav-link active" : "nav-link"}>
        {props.children}
      </A>
    </li>
  );
}

export function Header(): ReactNode {
  const state = useAuth();
  const path = usePathname();
  const user = state.user;
  return (
    <nav className="navbar navbar-light">
      <div className="container">
        <A href="/" className="navbar-brand">
          conduit
        </A>
        <ul className="nav navbar-nav pull-xs-right">
          <Item href="/" active={path === "/"}>
            Home
          </Item>
          {state.status === "authenticated" && user !== null ? (
            <>
              <Item href="/editor" active={path.startsWith("/editor")}>
                <i className="ion-compose"></i>&nbsp;New Article
              </Item>
              <Item href="/settings" active={path === "/settings"}>
                <i className="ion-gear-a"></i>&nbsp;Settings
              </Item>
              <Item href={profileHref(user.username)} active={path === profileHref(user.username)}>
                <img src={avatarOf(user.image)} className="user-pic" alt="" />
                {user.username}
              </Item>
            </>
          ) : state.status === "unavailable" ? (
            <li className="nav-item">
              <span className="nav-link connection-status" role="status">
                Connecting…
                <button
                  type="button"
                  onClick={() => {
                    void auth.start();
                  }}
                >
                  retry
                </button>
              </span>
            </li>
          ) : state.status === "unauthenticated" ? (
            <>
              <Item href="/login" active={path === "/login"}>
                Sign in
              </Item>
              <Item href="/register" active={path === "/register"}>
                Sign up
              </Item>
            </>
          ) : null}
        </ul>
      </div>
    </nav>
  );
}

export function Footer(): ReactNode {
  return (
    <footer>
      <div className="container">
        <A href="/" className="logo-font">
          conduit
        </A>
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
      <h1>Page not found</h1>
      <p>
        There is nothing here. <A href="/">Go to the home page</A>.
      </p>
    </div>
  );
}
