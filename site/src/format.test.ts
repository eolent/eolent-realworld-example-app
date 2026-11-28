import { describe, expect, it } from "vitest";
import { avatarOf, defaultAvatar, formatDate, pageOf, pagesOf, safeHttpUrl, textOf } from "./format.ts";

describe("the helpers of the pages", () => {
  it("uses the default avatar for a missing, empty or unsafe image", () => {
    expect(avatarOf(null)).toBe(defaultAvatar);
    expect(avatarOf("")).toBe(defaultAvatar);
    expect(avatarOf("javascript:alert(1)")).toBe(defaultAvatar);
    expect(avatarOf("data:text/html,<script>alert(1)</script>")).toBe(defaultAvatar);
    expect(avatarOf('https://example.com/img.jpg"onerror="alert(1)')).toBe(defaultAvatar);
    expect(avatarOf("https://example.com/me.jpg")).toBe("https://example.com/me.jpg");
  });

  it("accepts http(s) and site paths only", () => {
    expect(safeHttpUrl("/default-avatar.svg")).toBe("/default-avatar.svg");
    expect(safeHttpUrl("//evil.example/x.png")).toBeUndefined();
    expect(safeHttpUrl("ftp://example.com/x")).toBeUndefined();
  });

  it("shows null as empty, never as the text null", () => {
    expect(textOf(null)).toBe("");
    expect(textOf(undefined)).toBe("");
  });

  it("reads the page of a list and counts the pages of ten", () => {
    expect(pageOf(undefined)).toBe(1);
    expect(pageOf("2")).toBe(2);
    expect(pageOf(3)).toBe(3);
    expect(pageOf("-1")).toBe(1);
    expect(pageOf("x")).toBe(1);
    expect(pagesOf(0)).toEqual([1]);
    expect(pagesOf(15)).toEqual([1, 2]);
    expect(pagesOf(20)).toEqual([1, 2]);
  });

  it("formats a date and survives a bad one", () => {
    expect(formatDate("2026-01-20T10:00:00.000Z")).toBe("January 20, 2026");
    expect(formatDate("nonsense")).toBe("");
  });
});
