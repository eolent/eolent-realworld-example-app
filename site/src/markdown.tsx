// The article body is markdown, rendered on the client (frontend specification, routing). This renderer builds React elements from the text and never inserts HTML: raw HTML in the
// body is shown as text, links and images keep only http(s), mailto, paths and anchors. It covers the common markdown: headings, paragraphs, emphasis, code, fenced code, quotes,
// lists, rules, links and images. Headings start at h2: the page's h1 is the article's title.
import type { ReactNode } from "react";
import { safeHttpUrl, safeLink } from "./format.ts";

export type Block =
  | { readonly kind: "heading"; readonly level: number; readonly text: string }
  | { readonly kind: "paragraph"; readonly text: string }
  | { readonly kind: "code"; readonly text: string }
  | { readonly kind: "quote"; readonly blocks: readonly Block[] }
  | { readonly kind: "list"; readonly ordered: boolean; readonly items: readonly string[] }
  | { readonly kind: "rule" };

/** The blocks of a markdown text. */
export function parseBlocks(source: string): Block[] {
  const lines = source.replace(/\r\n?/g, "\n").split("\n");
  const blocks: Block[] = [];
  let i = 0;
  while (i < lines.length) {
    const line = lines[i] ?? "";
    if (line.trim() === "") {
      i++;
      continue;
    }
    const fence = /^\s*(```|~~~)/.exec(line);
    if (fence !== null) {
      const code: string[] = [];
      i++;
      while (i < lines.length && !(lines[i] ?? "").trim().startsWith(fence[1] ?? "```")) {
        code.push(lines[i] ?? "");
        i++;
      }
      i++;
      blocks.push({ kind: "code", text: code.join("\n") });
      continue;
    }
    const heading = /^(#{1,6})\s+(.*?)\s*#*\s*$/.exec(line);
    if (heading !== null) {
      blocks.push({ kind: "heading", level: (heading[1] ?? "#").length, text: heading[2] ?? "" });
      i++;
      continue;
    }
    if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(line)) {
      blocks.push({ kind: "rule" });
      i++;
      continue;
    }
    if (/^\s*>/.test(line)) {
      const quoted: string[] = [];
      while (i < lines.length && /^\s*>/.test(lines[i] ?? "")) {
        quoted.push((lines[i] ?? "").replace(/^\s*>\s?/, ""));
        i++;
      }
      blocks.push({ kind: "quote", blocks: parseBlocks(quoted.join("\n")) });
      continue;
    }
    const bullet = /^\s*([-*+]|\d+[.)])\s+/.exec(line);
    if (bullet !== null) {
      const ordered = /\d/.test(bullet[1] ?? "");
      const items: string[] = [];
      while (i < lines.length) {
        const current = lines[i] ?? "";
        const item = /^\s*([-*+]|\d+[.)])\s+(.*)$/.exec(current);
        if (item !== null && /\d/.test(item[1] ?? "") === ordered) {
          items.push(item[2] ?? "");
        } else if (current.trim() !== "" && /^\s{2,}/.test(current) && items.length > 0) {
          items[items.length - 1] += " " + current.trim();
        } else {
          break;
        }
        i++;
      }
      blocks.push({ kind: "list", ordered, items });
      continue;
    }
    const paragraph: string[] = [];
    while (i < lines.length) {
      const current = lines[i] ?? "";
      if (current.trim() === "" || /^(#{1,6})\s/.test(current) || /^\s*(```|~~~)/.test(current) || /^\s*>/.test(current) || /^\s*([-*+]|\d+[.)])\s+/.test(current)) {
        break;
      }
      paragraph.push(current.trim());
      i++;
    }
    blocks.push({ kind: "paragraph", text: paragraph.join(" ") });
  }
  return blocks;
}

const inlinePattern = /(`+)([\s\S]*?)\1|!\[([^\]]*)\]\(([^)\s]*)(?:\s+"[^"]*")?\)|\[([^\]]+)\]\(([^)\s]*)(?:\s+"[^"]*")?\)|(\*\*|__)([\s\S]+?)\7|(\*|_)([^\s*_][\s\S]*?)\9|<(https?:\/\/[^\s>]+)>/;

/** The inline elements of a text: code, images, links, strong and emphasis; everything else is text. */
export function renderInline(text: string, key = "i"): ReactNode[] {
  const nodes: ReactNode[] = [];
  let rest = text;
  let n = 0;
  while (rest.length > 0) {
    const match = inlinePattern.exec(rest);
    if (match === null) {
      nodes.push(rest);
      break;
    }
    if (match.index > 0) {
      nodes.push(rest.slice(0, match.index));
    }
    const k = `${key}.${n++}`;
    if (match[1] !== undefined) {
      nodes.push(<code key={k}>{match[2]}</code>);
    } else if (match[4] !== undefined) {
      const src = safeHttpUrl(match[4]);
      nodes.push(src === undefined ? match[3] ?? "" : <img key={k} src={src} alt={match[3] ?? ""} />);
    } else if (match[5] !== undefined) {
      const href = safeLink(match[6] ?? "");
      const children = renderInline(match[5], k);
      nodes.push(href === undefined ? <span key={k}>{children}</span> : <a key={k} href={href} rel="nofollow noopener noreferrer">{children}</a>);
    } else if (match[7] !== undefined) {
      nodes.push(<strong key={k}>{renderInline(match[8] ?? "", k)}</strong>);
    } else if (match[9] !== undefined) {
      nodes.push(<em key={k}>{renderInline(match[10] ?? "", k)}</em>);
    } else if (match[11] !== undefined) {
      nodes.push(<a key={k} href={match[11]} rel="nofollow noopener noreferrer">{match[11]}</a>);
    }
    rest = rest.slice(match.index + match[0].length);
  }
  return nodes;
}

function renderBlock(block: Block, key: string): ReactNode {
  switch (block.kind) {
    case "heading": {
      const level = Math.min(6, block.level + 1);
      const content = renderInline(block.text, key);
      return level === 2 ? <h2 key={key}>{content}</h2> : level === 3 ? <h3 key={key}>{content}</h3> : level === 4 ? <h4 key={key}>{content}</h4> : level === 5 ? <h5 key={key}>{content}</h5> : <h6 key={key}>{content}</h6>;
    }
    case "paragraph":
      return <p key={key}>{renderInline(block.text, key)}</p>;
    case "code":
      return (
        <pre key={key}>
          <code>{block.text}</code>
        </pre>
      );
    case "quote":
      return <blockquote key={key}>{block.blocks.map((b, i) => renderBlock(b, `${key}.${i}`))}</blockquote>;
    case "list": {
      const items = block.items.map((item, i) => <li key={`${key}.${i}`}>{renderInline(item, `${key}.${i}`)}</li>);
      return block.ordered ? <ol key={key}>{items}</ol> : <ul key={key}>{items}</ul>;
    }
    case "rule":
      return <hr key={key} />;
  }
}

/** The markdown as React elements. */
export function Markdown(props: { readonly source: string }): ReactNode {
  return <>{parseBlocks(props.source).map((block, i) => renderBlock(block, `b${i}`))}</>;
}
