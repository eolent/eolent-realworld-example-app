import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Markdown, safeHref } from "./markdown";

describe("Markdown", () => {
  it("renders headings, emphasis, lists and code as elements", () => {
    const { container } = render(<Markdown source={"# Title\n\nSome **bold** and *em* and `code`.\n\n- one\n- two\n\n```\nlet x = 1;\n```"} />);
    expect(container.querySelector("h1")?.textContent).toBe("Title");
    expect(container.querySelector("strong")?.textContent).toBe("bold");
    expect(container.querySelector("em")?.textContent).toBe("em");
    expect(container.querySelector("p code")?.textContent).toBe("code");
    expect(container.querySelectorAll("ul li")).toHaveLength(2);
    expect(container.querySelector("pre code")?.textContent).toBe("let x = 1;");
  });

  it("shows markup from the API as text, never as HTML", () => {
    const { container } = render(<Markdown source={'<script>alert("x")</script>\n\n<img src=x onerror="alert(1)">'} />);
    expect(container.querySelector("script")).toBeNull();
    expect(container.querySelector("img")).toBeNull();
    expect(container.textContent).toContain('<script>alert("x")</script>');
    expect(container.textContent).toContain('<img src=x onerror="alert(1)">');
  });

  it("links only to safe targets", () => {
    const { container } = render(<Markdown source={"[good](https://example.com) and [bad](javascript:alert(1))"} />);
    const links = container.querySelectorAll("a");
    expect(links).toHaveLength(1);
    expect(links[0]?.getAttribute("href")).toBe("https://example.com");
    expect(container.textContent).toContain("bad");
    expect(safeHref("data:text/html,x")).toBeUndefined();
    expect(safeHref("//evil.example")).toBeUndefined();
    expect(safeHref("/article/x")).toBe("/article/x");
  });

  it("ends on any text (no line makes it loop)", () => {
    const { container } = render(<Markdown source={"####### seven\n---\n> quoted\n1. first\n\n   \nlast"} />);
    expect(container.textContent).toContain("last");
  });
});
