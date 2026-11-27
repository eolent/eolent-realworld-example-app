import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react";
import type { ReactNode } from "react";
import { ApiError } from "@eolent/api-client";
import type { Problem } from "@eolent/api-client";
import { loadAccess } from "@eolent/core";
import type { Access } from "@eolent/core";
import { AccessProvider, AuthProvider } from "@eolent/core/react";
import {
  I18nProvider,
  ProblemAlert,
  Shell,
  createTranslator,
  loadTranslator,
  shellMessages,
  shellMessagesCs,
  useT,
} from "@eolent/shell";
import type { NavigateOptions, Translator } from "@eolent/shell";
import { Alert, AlertDescription, AlertTitle, Button, Card, CardContent, CardHeader, CardTitle, FormField, Input, Spinner, applyTheme } from "@eolent/ui";
import { createAppClient } from "./client.ts";
import type { AppClient } from "./client.ts";
import { AppClientProvider } from "./client-context.tsx";
import { catalog, registry } from "./modules/index.ts";
import { LoginRefused, createConduitSession } from "./session.ts";
import { signInMessages, signInMessagesCs } from "./sign-in.messages.ts";

const title = "RealWorld";

// The sign-in is RealWorld's own login (POST /api/users/login): the host issues its own tokens and has no identity provider. The token lives in sessionStorage; keep injected script out of the page.
const session = createConduitSession();

// The ended-session notice and the handling of a refused token need these two members of the session.
function required<T>(member: T | undefined, name: string): T {
  if (member === undefined) {
    throw new Error(`The session has no ${name}.`);
  }
  return member;
}
const hasEnded = required(session.hasEnded, "session.hasEnded");
const invalidate = required(session.invalidate, "session.invalidate");

/** The path and the query string of the address, and a move that may replace the history entry. */
function usePath(): [string, string, (path: string, options?: NavigateOptions) => void] {
  const [path, setPath] = useState(window.location.pathname);
  const [search, setSearch] = useState(window.location.search);
  useEffect(() => {
    const onPop = (): void => {
      setPath(window.location.pathname);
      setSearch(window.location.search);
    };
    window.addEventListener("popstate", onPop);
    return () => {
      window.removeEventListener("popstate", onPop);
    };
  }, []);
  const navigate = useCallback((next: string, options?: NavigateOptions) => {
    if (options?.replace === true) {
      window.history.replaceState(null, "", next);
    } else {
      window.history.pushState(null, "", next);
    }
    setPath(window.location.pathname);
    setSearch(window.location.search);
  }, []);
  return [path, search, navigate];
}

function problemOf(error: unknown): Problem {
  return error instanceof ApiError
    ? error.problem
    : { type: "urn:eolent:error:Eolent.Unexpected", title: "", status: 0, code: "Eolent.Unexpected", traceId: "" };
}

function SignIn(props: { readonly problem: Problem | undefined; readonly ended: boolean }): ReactNode {
  const t = useT();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [pending, setPending] = useState(false);
  const [refused, setRefused] = useState<string | undefined>();
  return (
    <div className="mx-auto flex max-w-xl flex-col gap-4 p-8">
      <Card>
        <CardHeader>
          <CardTitle as="h1">{title}</CardTitle>
        </CardHeader>
        <CardContent className="flex flex-col gap-4">
          {props.ended ? (
            <Alert>
              <AlertTitle>{t("shell.session.ended.title")}</AlertTitle>
              <AlertDescription>{t("shell.session.ended.detail")}</AlertDescription>
            </Alert>
          ) : null}
          <form
            noValidate
            className="flex flex-col gap-4"
            onSubmit={(event) => {
              event.preventDefault();
              setPending(true);
              setRefused(undefined);
              // The page stays where it was: the shell opens it once the access is loaded.
              session.login(email, password).then(
                () => {
                  setPending(false);
                },
                (error: unknown) => {
                  setPending(false);
                  setRefused(error instanceof LoginRefused && error.status === 401 ? t("realworld.signIn.refused") : t("realworld.signIn.failed"));
                },
              );
            }}
          >
            <FormField htmlFor="sign-in-email" label={t("realworld.signIn.email")} required>
              <Input id="sign-in-email" type="email" autoComplete="username" required value={email} onChange={(e) => { setEmail(e.target.value); }} />
            </FormField>
            <FormField htmlFor="sign-in-password" label={t("realworld.signIn.password")} required>
              <Input id="sign-in-password" type="password" autoComplete="current-password" required value={password} onChange={(e) => { setPassword(e.target.value); }} />
            </FormField>
            {refused === undefined ? null : (
              <Alert variant="destructive" role="alert">
                <AlertDescription>{refused}</AlertDescription>
              </Alert>
            )}
            <Button type="submit" disabled={pending || email.trim() === "" || password === ""}>
              {t("shell.session.signIn")}
            </Button>
          </form>
          {props.problem === undefined ? null : <ProblemAlert problem={props.problem} />}
        </CardContent>
      </Card>
    </div>
  );
}

type Phase =
  | { readonly kind: "starting" }
  | { readonly kind: "signedOut"; readonly problem?: Problem | undefined; readonly ended?: boolean }
  | { readonly kind: "loading" }
  | { readonly kind: "ready"; readonly access: Access; readonly client: AppClient };

export function App(): ReactNode {
  const user = useSyncExternalStore(session.subscribe, session.getUser);
  const [phase, setPhase] = useState<Phase>({ kind: "starting" });
  const [path, search, navigate] = usePath();
  const culture = useMemo(() => (window.navigator.languages.some((l) => l.startsWith("cs")) ? "cs" : "en"), []);
  const [translator, setTranslator] = useState<Translator | undefined>();
  // Whether the person is in the application: the host's 401 on the first call is an error to show, a later one ends the session.
  const ready = useRef(false);
  ready.current = phase.kind === "ready";

  useEffect(() => {
    applyTheme(document.documentElement, "system", window.matchMedia("(prefers-color-scheme: dark)").matches);
  }, []);

  // The texts: the backend's localization resources, over the texts of the modules.
  const fallback = useMemo(
    () => ({ ...shellMessages, ...signInMessages, ...(culture === "cs" ? { ...shellMessagesCs, ...signInMessagesCs } : {}), ...catalog.forCulture(culture) }),
    [culture],
  );
  useEffect(() => {
    let current = true;
    loadTranslator(async (c) => (await fetch(`/api/v1/localization/resources/${c}`)).json(), culture, fallback).then(
      (loaded) => {
        if (current) {
          setTranslator(loaded);
        }
      },
      () => {
        if (current) {
          setTranslator(createTranslator({ culture, messages: {}, fallback }));
        }
      },
    );
    return () => {
      current = false;
    };
  }, [culture, fallback]);

  // Start from the stored session (a reload keeps it; a new tab signs in again).
  useEffect(() => {
    let current = true;
    void session.getToken().then(() => {
      if (current) {
        setPhase({ kind: "loading" });
      }
    });
    return () => {
      current = false;
    };
  }, []);

  // A login on the sign-in page: load what the person may do.
  useEffect(() => {
    if (phase.kind === "signedOut" && user !== undefined) {
      setPhase({ kind: "loading" });
    }
  }, [phase, user]);

  // Signed in: the host says what the person may do (GET /api/v1/me/access).
  useEffect(() => {
    if (phase.kind !== "loading" && phase.kind !== "ready") {
      return;
    }
    if (user === undefined) {
      // A session lost without a sign-out (expired, not renewed, refused by the host) says so; a sign-out by the person does not.
      setPhase({ kind: "signedOut", ended: hasEnded() });
      return;
    }
    if (phase.kind === "ready") {
      return;
    }
    let current = true;
    const client = createAppClient({
      baseUrl: "",
      getToken: session.getToken,
      getLanguage: () => culture,
      // The host refused the token (revoked, or the session is over): drop it so that the person sees "Your session has ended" and not an error on every page. Not while the access is loaded: that 401 is shown as it is.
      onUnauthorized: ({ sentToken }) => {
        if (sentToken && ready.current) {
          void invalidate();
        }
      },
    });
    loadAccess(() => client.get("/api/v1/me/access", {})).then(
      (access) => {
        if (current) {
          setPhase({ kind: "ready", access, client });
        }
      },
      (error: unknown) => {
        if (current) {
          setPhase({ kind: "signedOut", problem: problemOf(error) });
        }
      },
    );
    return () => {
      current = false;
    };
  }, [phase, user, culture]);

  // The first page the person may open, when the address is the root.
  useEffect(() => {
    if (phase.kind === "ready" && (path === "/" || path === "")) {
      const first = registry.menu(phase.access)[0];
      const route = registry.routes(phase.access).find((r) => r.id === first?.route);
      if (route !== undefined) {
        navigate(route.path, { replace: true });
      }
    }
  }, [phase, path, navigate]);

  if (translator === undefined || phase.kind === "starting" || phase.kind === "loading") {
    return (
      <div className="p-8">
        <Spinner label="Loading…" />
      </div>
    );
  }
  return (
    <I18nProvider translator={translator}>
      {phase.kind === "signedOut" ? (
        <SignIn problem={phase.problem} ended={phase.ended === true} />
      ) : (
        <AuthProvider session={session}>
          <AccessProvider access={phase.access}>
            <AppClientProvider client={phase.client}>
              <Shell
                registry={registry}
                access={phase.access}
                path={path}
                search={search}
                onNavigate={navigate}
                title={title}
                user={user}
                onSignOut={() => {
                  void session.signOut();
                }}
              />
            </AppClientProvider>
          </AccessProvider>
        </AuthProvider>
      )}
    </I18nProvider>
  );
}
