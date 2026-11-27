// A small Markdown renderer that builds React elements, never HTML: text from the API is never inserted as markup, so a body with <script> or an onerror attribute is shown as text.
// It covers what articles use: headings, paragraphs, lists, block quotes, fenced code, horizontal rules, and inline code, strong, emphasis and links (http, https, mailto and site paths only).
import type { ReactNode } from "react";

/** A link target that is safe to put in an href: http(s), mailto, or a path of the site; anything else (javascript:, data:) is refused. */
export function safeHref(target: string): string | undefined {
  const value = target.trim();
  if (/^(https?:|mailto:)/i.test(value)) {
    return value;
  }
  if (value.startsWith("/") && !value.startsWith("//")) {
    return value;
  }
  if (value.startsWith("#")) {
    return value;
  }
  return undefined;
}

/** The inline elements of a line of text. */
export function renderInline(text: string, keyPrefix = "i"): ReactNode[] {
  const nodes: ReactNode[] = [];
  // code, strong (** or __), emphasis (* or _), link
  const pattern = /(`[^`]+`)|(\*\*[^*]+\*\*|__[^_]+__)|(\*[^*\s][^*]*\*|_[^_\s][^_]*_)|(\[[^\]]+\]\([^)\s]+\))/g;
  let last = 0;
  let index = 0;
  for (const match of text.matchAll(pattern)) {
    const start = match.index;
    if (start > last) {
      nodes.push(text.slice(last, start));
    }
    const token = match[0];
    const key = `${keyPrefix}-${String(index++)}`;
    if (match[1]) {
      nodes.push(<code key={key}>{token.slice(1, -1)}</code>);
    } else if (match[2]) {
      nodes.push(<strong key={key}>{renderInline(token.slice(2, -2), key)}</strong>);
    } else if (match[3]) {
      nodes.push(<em key={key}>{renderInline(token.slice(1, -1), key)}</em>);
    } else {
      const close = token.indexOf("](");
      const label = token.slice(1, close);
      const href = safeHref(token.slice(close + 2, -1));
      nodes.push(
        href ? (
          <a key={key} href={href} rel="noopener noreferrer nofollow">
            {renderInline(label, key)}
          </a>
        ) : (
          <span key={key}>{renderInline(label, key)}</span>
        ),
      );
    }
    last = start + token.length;
  }
  if (last < text.length) {
    nodes.push(text.slice(last));
  }
  return nodes;
}

function inlineLines(lines: readonly string[], key: string): ReactNode[] {
  const nodes: ReactNode[] = [];
  lines.forEach((line, i) => {
    if (i > 0) {
      nodes.push(<br key={`${key}-br-${String(i)}`} />);
    }
    nodes.push(...renderInline(line, `${key}-${String(i)}`));
  });
  return nodes;
}

/** The blocks of a Markdown text, as React elements. */
export function renderMarkdown(source: string): ReactNode[] {
  const lines = source.replace(/\r\n?/g, "\n").split("\n");
  const blocks: ReactNode[] = [];
  let i = 0;
  let n = 0;
  const key = (): string => `b${String(n++)}`;
  while (i < lines.length) {
    const line = lines[i] ?? "";
    if (line.trim() === "") {
      i++;
      continue;
    }
    if (line.trimStart().startsWith("```")) {
      const code: string[] = [];
      i++;
      while (i < lines.length && !(lines[i] ?? "").trimStart().startsWith("```")) {
        code.push(lines[i] ?? "");
        i++;
      }
      i++;
      blocks.push(
        <pre key={key()}>
          <code>{code.join("\n")}</code>
        </pre>,
      );
      continue;
    }
    const heading = /^(#{1,6})\s+(.*)$/.exec(line);
    if (heading) {
      const level = heading[1]?.length ?? 1;
      const content = renderInline(heading[2] ?? "", `h${String(n)}`);
      const k = key();
      blocks.push(
        level === 1 ? <h1 key={k}>{content}</h1> : level === 2 ? <h2 key={k}>{content}</h2> : level === 3 ? <h3 key={k}>{content}</h3> : level === 4 ? <h4 key={k}>{content}</h4> : level === 5 ? <h5 key={k}>{content}</h5> : <h6 key={k}>{content}</h6>,
      );
      i++;
      continue;
    }
    if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(line)) {
      blocks.push(<hr key={key()} />);
      i++;
      continue;
    }
    if (/^\s*[-*+]\s+/.test(line) || /^\s*\d+[.)]\s+/.test(line)) {
      const ordered = /^\s*\d+[.)]\s+/.test(line);
      const marker = ordered ? /^\s*\d+[.)]\s+/ : /^\s*[-*+]\s+/;
      const items: string[] = [];
      while (i < lines.length && marker.test(lines[i] ?? "")) {
        items.push((lines[i] ?? "").replace(marker, ""));
        i++;
      }
      const k = key();
      const children = items.map((item, j) => <li key={`${k}-${String(j)}`}>{renderInline(item, `${k}-${String(j)}`)}</li>);
      blocks.push(ordered ? <ol key={k}>{children}</ol> : <ul key={k}>{children}</ul>);
      continue;
    }
    if (line.trimStart().startsWith(">")) {
      const quoted: string[] = [];
      while (i < lines.length && (lines[i] ?? "").trimStart().startsWith(">")) {
        quoted.push((lines[i] ?? "").trimStart().replace(/^>\s?/, ""));
        i++;
      }
      blocks.push(<blockquote key={key()}>{renderMarkdown(quoted.join("\n"))}</blockquote>);
      continue;
    }
    const paragraph: string[] = [];
    while (i < lines.length) {
      const l = lines[i] ?? "";
      if (paragraph.length > 0 && (l.trim() === "" || /^(#{1,6})\s/.test(l) || l.trimStart().startsWith("```") || l.trimStart().startsWith(">") || /^\s*[-*+]\s+/.test(l) || /^\s*\d+[.)]\s+/.test(l))) {
        break;
      }
      paragraph.push(l);
      i++;
    }
    const k = key();
    blocks.push(<p key={k}>{inlineLines(paragraph, k)}</p>);
  }
  return blocks;
}

export function Markdown(props: { readonly source: string }): ReactNode {
  return <>{renderMarkdown(props.source)}</>;
}
