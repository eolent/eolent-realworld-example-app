// Small pure helpers of the pages.

export const defaultAvatar = "/default-avatar.svg";

/** The address of an avatar: the user's image when it is an http(s) address without characters that break out of an attribute, otherwise the default avatar. */
export function avatarOf(image: string | null | undefined): string {
  return safeHttpUrl(image) ?? defaultAvatar;
}

/** The text when it is an absolute http(s) URL (or a path on this site) that is safe to put in src/href; undefined otherwise (javascript:, data:, quotes...). */
export function safeHttpUrl(text: string | null | undefined): string | undefined {
  const value = (text ?? "").trim();
  if (value.length === 0 || /["'<>\s`\\]/.test(value)) {
    return undefined;
  }
  if (value.startsWith("/") && !value.startsWith("//")) {
    return value;
  }
  try {
    const url = new URL(value);
    return url.protocol === "http:" || url.protocol === "https:" ? value : undefined;
  } catch {
    return undefined;
  }
}

/** A link target for markdown: http(s), mailto, a path or an anchor; nothing else. */
export function safeLink(text: string): string | undefined {
  const value = text.trim();
  if (value.startsWith("#")) {
    return /["'<>\s`\\]/.test(value) ? undefined : value;
  }
  if (value.startsWith("mailto:")) {
    return /["'<>\s`\\]/.test(value) ? undefined : value;
  }
  return safeHttpUrl(value);
}

/** "January 20, 2026". */
export function formatDate(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? "" : date.toLocaleDateString("en-US", { month: "long", day: "numeric", year: "numeric" });
}

/** A text the API may send as null, shown as empty. */
export function textOf(value: string | null | undefined): string {
  return value ?? "";
}

/** The page of a list from the search (1 when missing or not a positive whole number). */
export function pageOf(value: unknown): number {
  const n = typeof value === "number" ? value : typeof value === "string" ? Number(value) : NaN;
  return Number.isInteger(n) && n > 1 ? n : 1;
}

export const pageSize = 10;

/** The numbers of the pages of a list of `count` items. */
export function pagesOf(count: number): number[] {
  const pages = Math.max(1, Math.ceil(Math.max(0, count) / pageSize));
  return Array.from({ length: pages }, (_, i) => i + 1);
}
