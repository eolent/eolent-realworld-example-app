import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

// The site calls the RealWorld surface at VITE_API_URL (dev/site-up.sh sets it from SITE_API_URL); the host allows the site's origin in Development only (CORS).
export default defineConfig({
  plugins: [react()],
  server: { port: 3000, strictPort: true },
  preview: { port: 3000, strictPort: true },
  test: { environment: "jsdom", setupFiles: ["src/test-setup.ts"] },
});
