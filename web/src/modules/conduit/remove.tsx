// The remove action of the Conduit admin screens. The generated screens have none; it is gated by the Moderate permission of the entity, never by Delete: a member holds Delete for its own
// rows (the public site uses it), but the admin removes rows as a moderator, and the backend lets a native DELETE of another's row through only with Moderate.
import { useState } from "react";
import type { ReactNode } from "react";
import { ProblemAlert, useT } from "@eolent/shell";
import type { Problem } from "@eolent/api-client";
import { ApiError } from "@eolent/api-client";
import { Allowed } from "@eolent/core/react";
import { Button } from "@eolent/ui";

export function RemoveAction(props: {
  readonly permission: "Conduit.Articles.Moderate" | "Conduit.Comments.Moderate";
  readonly label: string;
  readonly name: string;
  readonly remove: () => Promise<unknown>;
  readonly onRemoved: () => void;
}): ReactNode {
  const t = useT();
  const [pending, setPending] = useState(false);
  const [problem, setProblem] = useState<Problem | undefined>();
  return (
    <Allowed permission={props.permission}>
      <Button
        variant="destructive"
        size="sm"
        aria-label={`${t(props.label)}: ${props.name}`}
        disabled={pending}
        onClick={() => {
          if (!window.confirm(`${t(props.label)}: ${props.name}?`)) {
            return;
          }
          setPending(true);
          setProblem(undefined);
          props.remove().then(
            () => {
              setPending(false);
              props.onRemoved();
            },
            (error: unknown) => {
              setPending(false);
              setProblem(error instanceof ApiError ? error.problem : { type: "", title: String(error), status: 0, code: "Eolent.Unexpected", traceId: "" });
            },
          );
        }}
      >
        {t(props.label)}
      </Button>
      {problem === undefined ? null : <ProblemAlert problem={problem} />}
    </Allowed>
  );
}
