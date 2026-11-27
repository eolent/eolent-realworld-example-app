// Small helpers of presentation.

/** The address of an avatar: the user's image when it is a web address, the default avatar otherwise (an empty, missing or non-http image never reaches the src). */
export function avatarOf(image: string | null | undefined): string {
  const value = image?.trim();
  if (value && /^https?:\/\//i.test(value)) {
    return value;
  }
  return "/default-avatar.svg";
}

/** "January 20, 2026", or the raw text when it is not a date. */
export function formatDate(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return date.toLocaleDateString("en-US", { year: "numeric", month: "long", day: "numeric" });
}

/** The page links to show for a list: every page up to 7, otherwise the first, the last and the two around the current one, with null for a gap. */
export function pageNumbers(current: number, total: number): (number | null)[] {
  if (total <= 1) {
    return [];
  }
  if (total <= 7) {
    return Array.from({ length: total }, (_, i) => i + 1);
  }
  const wanted = new Set([1, total, current - 2, current - 1, current, current + 1, current + 2].filter((n) => n >= 1 && n <= total));
  const sorted = [...wanted].sort((a, b) => a - b);
  const result: (number | null)[] = [];
  let previous = 0;
  for (const n of sorted) {
    if (n - previous > 1) {
      result.push(null);
    }
    result.push(n);
    previous = n;
  }
  return result;
}

/** The number of pages for a count. */
export function pageCount(count: number, size: number): number {
  return Math.max(0, Math.ceil(count / size));
}

/** A page number from the URL: a whole number of at least 1, else 1. */
export function parsePage(value: unknown): number {
  const n = typeof value === "number" ? value : typeof value === "string" ? Number(value) : NaN;
  return Number.isInteger(n) && n >= 1 ? n : 1;
}
