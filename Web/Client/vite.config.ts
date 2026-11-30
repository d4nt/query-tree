import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Dev server: the SPA runs on :5173 and proxies everything the ASP.NET Core app owns,
// so it stays same-origin with the real backend (cookie auth + anti-forgery).
// Start the backend first: `dotnet run --project ../` (http://localhost:54182).
const backend = process.env.QUERYTREE_BACKEND ?? 'http://localhost:54182';
const proxied = ['/api', '/Account', '/legacy', '/hangfire', '/images', '/favicon.ico', '/css', '/js', '/fonts', '/lib'];

export default defineConfig({
  plugins: [react()],
  // Relative asset URLs: the server adds <base href> for sub-folder hosting (Web/Api/SpaIndex.cs).
  base: './',
  server: {
    port: 5173,
    proxy: Object.fromEntries(proxied.map((p) => [p, { target: backend, changeOrigin: false }])),
  },
  build: {
    outDir: 'dist',
    assetsDir: 'assets',
    sourcemap: false,
  },
});
