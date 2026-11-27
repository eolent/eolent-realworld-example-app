// The remove action of the moderated screens (Article, Comment). Written by hand: the generated screens have no remove action.
import { useState } from "react";
import type { ReactNode } from "react";
import { Allowed } from "@eolent/core/react";
import { ProblemAlert, useT } from "@eolent/shell";
import { useChange } from "@eolent/shell/data";
import { Button, ConfirmDialog } from "@eolent/ui";

/** The permissions that show a remove action: moderation only. A member holds `Delete` for its own rows and still sees no remove action in the admin screens. */
export type ModeratePermission = "Conduit.Articles.Moderate" | "Conduit.Comments.Moderate";

/**
 * A remove button with a confirmation, shown only to a caller that holds `permission` (a `Moderate` permission, never `Delete`). The backend's native `DELETE` checks the same thing again (with `If-Match`),
 * so the button is a convenience, not the rule.
 */
export function RemoveAction(props: {
  readonly permission: ModeratePermission;
  /** The texts' prefix: `conduit.article` or `conduit.comment`. */
  readonly texts: "conduit.article" | "conduit.comment";
  /** What is removed, for the button's accessible name and the question. */
  readonly name: string;
  readonly remove: () => Promise<unknown>;
  readonly onRemoved: () => void;
}): ReactNode {
  const t = useT();
  const change = useChange();
  const [asking, setAsking] = useState(false);
  return (
    <Allowed permission={props.permission}>
      <Button
        variant="destructive"
        size="sm"
        aria-label={`${t(`${props.texts}.remove`)}: ${props.name}`}
        onClick={() => {
          change.clear();
          setAsking(true);
        }}
      >
        {t(`${props.texts}.remove`)}
      </Button>
      <ConfirmDialog
        open={asking}
        destructive
        pending={change.pending}
        title={t(`${props.texts}.remove.title`)}
        confirmLabel={t(`${props.texts}.remove`)}
        cancelLabel={t(`${props.texts}.cancel`)}
        onCancel={() => {
          setAsking(false);
        }}
        onConfirm={() => {
          void change.run(async () => {
            await props.remove();
            return true;
          }).then((done) => {
            if (done === true) {
              setAsking(false);
              props.onRemoved();
            }
          });
        }}
      >
        <p>{props.name}</p>
        <p>{t(`${props.texts}.remove.detail`)}</p>
        {change.problem === undefined ? null : <ProblemAlert problem={change.problem} />}
      </ConfirmDialog>
    </Allowed>
  );
}
