import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// build ไปไว้ที่ wwwroot/console ของ ActionService (เสิร์ฟที่ /console/)
export default defineConfig({
  base: '/console/',
  plugins: [react()],
  build: { outDir: '../../src/ActionService/wwwroot/console', emptyOutDir: true },
  server: { proxy: { '/api': 'http://localhost:8080' } }
})
