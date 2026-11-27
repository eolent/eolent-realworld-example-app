import type { ReactNode } from "react";

/** The error list of the templates (`ul.error-messages`); each line is text, never HTML. */
export function ErrorList(props: { readonly messages: readonly string[] | null | undefined }): ReactNode {
  if (!props.messages || props.messages.length === 0) {
    return null;
  }
  return (
    <ul className="error-messages">
      {props.messages.map((message, i) => (
        <li key={i}>{message}</li>
      ))}
    </ul>
  );
}
