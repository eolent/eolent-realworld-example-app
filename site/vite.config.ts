import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

// The address of the RealWorld API is fixed at build time (VITE_API_URL; dev/site-up.sh sets it from SITE_API_URL). No Tailwind, no @eolent/ui: the markup is the RealWorld templates'.
export default defineConfig({
  plugins: [react()],
  server: { port: 3000, strictPort: true },
  preview: { port: 3000, strictPort: true },
  test: { environment: "jsdom" },
});
