// Where the RealWorld surface is: the build takes it from VITE_API_URL (dev/site-up.sh sets it from SITE_API_URL). No address is fixed in the code but the default for a person who runs the site by hand.
export const apiBaseUrl: string = (import.meta.env.VITE_API_URL as string | undefined)?.trim() || "http://localhost:8000/api";

/** Articles on one page of a list (the selectors contract: page 2 of 15 articles has 5). */
export const pageSize = 10;
