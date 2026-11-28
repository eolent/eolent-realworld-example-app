// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Markdown, parseBlocks } from "./markdown.tsx";

const html = (source: string): HTMLElement => render(<Markdown source={source} />).container;

describe("the markdown of an article body", () => {
  it("renders paragraphs, headings below h1, emphasis, code, lists, quotes and rules", () => {
    const el = html("# Title\n\nSome **bold** and *em* and `code`.\n\n- one\n- two\n\n1. first\n2. second\n\n> quoted\n\n---\n\n```\nlet x = 1;\n```");
    expect(el.querySelector("h1")).toBeNull();
    expect(el.querySelector("h2")?.textContent).toBe("Title");
    expect(el.querySelector("strong")?.textContent).toBe("bold");
    expect(el.querySelector("em")?.textContent).toBe("em");
    expect(el.querySelector("p code")?.textContent).toBe("code");
    expect(el.querySelectorAll("ul li")).toHaveLength(2);
    expect(el.querySelectorAll("ol li")).toHaveLength(2);
    expect(el.querySelector("blockquote p")?.textContent).toBe("quoted");
    expect(el.querySelector("hr")).not.toBeNull();
    expect(el.querySelector("pre code")?.textContent).toBe("let x = 1;");
  });

  it("keeps a single paragraph of plain text as one p", () => {
    const el = html("This is the body content for test article created at 1. It contains enough text.");
    expect(el.querySelectorAll("p")).toHaveLength(1);
  });

  it.each([
    "<script>alert(1)</script>",
    '<img src=x onerror="alert(1)">',
    '<svg onload="alert(1)">',
    '<iframe srcdoc="<script>alert(1)</script>">',
    '<a href="javascript:alert(1)">click me</a>',
    '<div onmouseover="alert(1)">hover me</div>',
  ])("shows raw HTML as text: %s", (payload) => {
    const el = html(`Before payload: ${payload} After payload`);
    expect(el.querySelector("script, img, svg, iframe, a, div[onmouseover]")).toBeNull();
    expect(el.textContent).toContain(payload);
  });

  it("keeps only safe link and image targets", () => {
    const el = html("[ok](https://example.com) [bad](javascript:alert(1)) ![pic](https://example.com/a.png) ![x](data:text/html,hi)");
    const links = [...el.querySelectorAll("a")].map((a) => a.getAttribute("href"));
    expect(links).toEqual(["https://example.com"]);
    expect([...el.querySelectorAll("img")].map((i) => i.getAttribute("src"))).toEqual(["https://example.com/a.png"]);
  });

  it("parses a fence that is not closed to the end", () => {
    expect(parseBlocks("```\ncode")).toEqual([{ kind: "code", text: "code" }]);
  });
});
