import { describe, expect, it } from "vitest";
import { avatarOf, formatDate, pageCount, pageNumbers, parsePage } from "./format";
import { homeSearch, pageSearch } from "./router";
import { addTag } from "./pages/Editor";
import { listQuery } from "./components/ArticleList";

describe("avatarOf", () => {
  it("uses the default avatar for no image, an empty one or one that is not a web address", () => {
    expect(avatarOf(null)).toBe("/default-avatar.svg");
    expect(avatarOf("")).toBe("/default-avatar.svg");
    expect(avatarOf("   ")).toBe("/default-avatar.svg");
    expect(avatarOf("javascript:alert(1)")).toBe("/default-avatar.svg");
    expect(avatarOf("https://example.com/me.png")).toBe("https://example.com/me.png");
  });
});

describe("pages", () => {
  it("counts pages of ten", () => {
    expect(pageCount(0, 10)).toBe(0);
    expect(pageCount(10, 10)).toBe(1);
    expect(pageCount(15, 10)).toBe(2);
  });

  it("lists every page up to seven and a window with gaps beyond", () => {
    expect(pageNumbers(1, 1)).toEqual([]);
    expect(pageNumbers(2, 2)).toEqual([1, 2]);
    expect(pageNumbers(1, 30)).toEqual([1, 2, 3, null, 30]);
    expect(pageNumbers(15, 30)).toEqual([1, null, 13, 14, 15, 16, 17, null, 30]);
  });

  it("reads a page from the URL, 1 for anything that is not a page", () => {
    expect(parsePage("3")).toBe(3);
    expect(parsePage(2)).toBe(2);
    expect(parsePage("0")).toBe(1);
    expect(parsePage("-2")).toBe(1);
    expect(parsePage("x")).toBe(1);
    expect(parsePage(undefined)).toBe(1);
  });

  it("asks for the right slice of a list", () => {
    expect(listQuery({ tag: "dragons" }, 2)).toEqual({ tag: "dragons", offset: 10, limit: 10 });
    expect(listQuery({ author: "jane" }, 1)).toEqual({ author: "jane", offset: 0, limit: 10 });
    expect(listQuery({ favorited: "jane" }, 3)).toEqual({ favorited: "jane", offset: 20, limit: 10 });
  });
});

describe("the search of the routes", () => {
  it("keeps feed=following and a page above 1, and drops the rest", () => {
    expect(homeSearch({ feed: "following", page: 2 })).toEqual({ feed: "following", page: 2 });
    expect(homeSearch({ feed: "other", page: 1 })).toEqual({});
    expect(homeSearch({ page: "x", extra: true })).toEqual({});
    expect(pageSearch({ page: 3 })).toEqual({ page: 3 });
  });
});

describe("tags of the editor", () => {
  it("adds trimmed tags once, in the order of entry", () => {
    expect(addTag(["a"], " b ")).toEqual(["a", "b"]);
    expect(addTag(["a"], "a")).toEqual(["a"]);
    expect(addTag(["a"], "  ")).toEqual(["a"]);
  });
});

describe("formatDate", () => {
  it("writes a date in English and leaves what is not one", () => {
    expect(formatDate("2026-01-20T10:00:00.000Z")).toBe("January 20, 2026");
    expect(formatDate("soon")).toBe("soon");
  });
});
