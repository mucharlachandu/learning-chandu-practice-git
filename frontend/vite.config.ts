import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The SPA and API share one origin: in development Vite proxies /api to Kestrel;
// in production the API serves the built files from wwwroot (see Dockerfile).
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: { '/api': { target: 'http://localhost:5018', changeOrigin: false } },
  },
  build: { outDir: 'dist', sourcemap: false },
})
