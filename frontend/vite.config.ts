import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import path from 'node:path'

// Windows: a terminal that starts in "c:\..." (small drive letter, e.g. VS Code) makes the bundler see every package twice ("C:" and "c:"), so the
// production bundle gets two copies of React / the router / React Query and the app fails with "Cannot read properties of null (reading 'useState')".
// The project root is therefore always written with a capital drive letter.
const root = import.meta.dirname.replace(/^[a-z]:/, (d) => d.toUpperCase())

export default defineConfig({
  root,
  plugins: [react(), tailwindcss()],
  resolve: { alias: { '@': path.resolve(root, 'src') } },
  server: { port: 5173 },
})
